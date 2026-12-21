using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VzDisasm
{
    // Talks to an OpenAI-compatible chat completions endpoint. Everything here is best
    // effort by design: a missing key, a dead endpoint or a malformed reply prints a
    // warning on stderr and the batch is skipped. Annotation never changes the exit code.
    public class AiAnnotator
    {
        private const string SystemPrompt =
            "You annotate Z80 assembly for the VZ-300 home computer. For each numbered assembly " +
            "line you receive, reply with one short lowercase comment explaining what the line " +
            "does, in the context of the other lines you are given. Reply with exactly one line " +
            "per input line, formatted as \"N: comment\", using the same numbering. Do not add " +
            "extra commentary, blank lines, or renumber.";

        private const string DefaultUrl = "https://api.openai.com/v1";
        private const string DefaultModel = "gpt-4o-mini";

        //The plan said 10 seconds; raised to 30 because a cold connection to a hosted
        //endpoint routinely exceeds 10s and a failed batch just costs a retry later.
        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

        private readonly string url;
        private readonly string model;
        private readonly string apiKey;
        private readonly HttpClient http = new HttpClient();

        private AiAnnotator(string url, string model, string apiKey)
        {
            this.url = url;
            this.model = model;
            this.apiKey = apiKey;
            http.Timeout = RequestTimeout;
        }

        //Reads configuration from the environment, falling back to vzdisasm.config next
        //to the exe (ai.url=, ai.key=, ai.model= lines). Fails only when no key is set.
        public static bool TryCreate(out AiAnnotator annotator, out string warning)
        {
            annotator = null;
            warning = null;

            var url = Environment.GetEnvironmentVariable("VZDISASM_AI_URL");
            var key = Environment.GetEnvironmentVariable("VZDISASM_AI_KEY");
            var model = Environment.GetEnvironmentVariable("VZDISASM_AI_MODEL");

            if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(key) || string.IsNullOrEmpty(model))
            {
                var configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "vzdisasm.config");
                if (File.Exists(configPath))
                {
                    foreach (var raw in File.ReadAllLines(configPath))
                    {
                        var line = raw.Trim();
                        if (line.Length == 0 || line.StartsWith("#"))
                            continue;
                        var equals = line.IndexOf('=');
                        if (equals <= 0)
                            continue;
                        var name = line.Substring(0, equals).Trim().ToLowerInvariant();
                        var value = line.Substring(equals + 1).Trim();
                        if (name == "ai.url" && string.IsNullOrEmpty(url)) url = value;
                        else if (name == "ai.key" && string.IsNullOrEmpty(key)) key = value;
                        else if (name == "ai.model" && string.IsNullOrEmpty(model)) model = value;
                    }
                }
            }

            if (string.IsNullOrEmpty(key))
            {
                warning = "no API key (set VZDISASM_AI_KEY, or ai.key= in vzdisasm.config beside the exe)";
                return false;
            }

            annotator = new AiAnnotator(
                string.IsNullOrEmpty(url) ? DefaultUrl : url.TrimEnd('/'),
                string.IsNullOrEmpty(model) ? DefaultModel : model,
                key.Trim());
            return true;
        }

        //Returns one comment per input line, or null when the request failed outright
        //after printing a warning. A line the model did not comment on stays null.
        public List<string> Annotate(List<string> rows)
        {
            var prompt = new StringBuilder();
            for (var i = 0; i < rows.Count; i++)
            {
                prompt.Append(i + 1).Append(". ").Append(rows[i]).Append('\n');
            }

            try
            {
                var response = Post(prompt.ToString());
                return ParseComments(response, rows.Count);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("VzDisasm: AI request failed: " + Unwrap(ex).Message);
                return null;
            }
        }

        private string Post(string userContent)
        {
            var request = new Dictionary<string, object>
            {
                { "model", model },
                { "temperature", 0.0 },
                { "max_tokens", 512 },
                { "messages", new List<object>
                    {
                        new Dictionary<string, object> { { "role", "system" }, { "content", SystemPrompt } },
                        new Dictionary<string, object> { { "role", "user" }, { "content", userContent } },
                    } },
            };

            var content = new StringContent(JsonSerializer.Serialize(request), Encoding.UTF8, "application/json");
            content.Headers.Add("Authorization", "Bearer " + apiKey);

            var response = http.PostAsync(url + "/chat/completions", content).Result;
            var body = response.Content.ReadAsStringAsync().Result;
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException("HTTP " + (int)response.StatusCode + ": " + Truncate(body));
            return body;
        }

        //Pulls the reply text out of a chat completions response and maps "N: comment"
        //lines back to input row indexes.
        private List<string> ParseComments(string body, int rowCount)
        {
            var result = new List<string>();
            for (var i = 0; i < rowCount; i++)
                result.Add(null);

            string text;
            using (var document = JsonDocument.Parse(body))
            {
                JsonElement choices;
                if (!document.RootElement.TryGetProperty("choices", out choices)
                    || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
                    throw new InvalidDataException("no choices in reply: " + Truncate(body));

                var choice = choices[0];
                JsonElement message;
                if (choice.ValueKind != JsonValueKind.Object || !choice.TryGetProperty("message", out message))
                    throw new InvalidDataException("no choices in reply: " + Truncate(body));

                JsonElement content;
                if (message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("content", out content)
                    || content.ValueKind != JsonValueKind.String)
                    throw new InvalidDataException("empty reply content");
                text = content.GetString();
            }

            var linePattern = new Regex(@"^\s*(\d+)[:.)]?\s+(.*)$");
            foreach (var raw in text.Split('\n'))
            {
                var match = linePattern.Match(raw);
                if (!match.Success)
                    continue;
                var number = int.Parse(match.Groups[1].Value);
                if (number >= 1 && number <= rowCount)
                    result[number - 1] = match.Groups[2].Value.Trim();
            }

            return result;
        }

        private static Exception Unwrap(Exception ex)
        {
            var aggregate = ex as AggregateException;
            return aggregate != null && aggregate.InnerExceptions.Count > 0 ? aggregate.InnerExceptions[0] : ex;
        }

        private static string Truncate(string text)
        {
            if (text == null)
                return "(no body)";
            text = text.Trim();
            return text.Length <= 300 ? text : text.Substring(0, 300) + "...";
        }
    }
}