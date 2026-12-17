using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using static System.Windows.Forms.AxHost;

namespace VzEmulator.Screen
{
    internal class SearchResultsAnnotator : IAnnotator
    {
        public HashSet<int> SearchResults = new HashSet<int>();

        //The row the machine is executing, marked by the code view that follows it. Kept in its own
        //set and drawn in its own colour, because the code view marks both into the same screen and
        //two highlights that look alike do not say which of the two they are. Empty everywhere
        //else, so nothing else draws it.
        public HashSet<int> FollowResults = new HashSet<int>();

        //Words in the byte view's decoded mode that could be addresses. Only the decoded view
        //fills it, and it clears it on every pass, so nothing else draws it.
        public HashSet<int> PointerResults = new HashSet<int>();

        //Runs of printable bytes in the byte view's decoded mode. Filled and cleared the same
        //way as the pointer set.
        public HashSet<int> StringResults = new HashSet<int>();

        public void PostRender(int x, int y, int offset, int scale, byte c, Rectangle destRect, Graphics gr)
        {
            //Kinds of mark: what a search found, words that could be addresses, runs of
            //printable bytes, and where the machine is. The four sets never overlap in
            //practice - the pointer and string sets are only filled by the byte view's
            //decoded mode, the follow set only by the code view - so the order below is a
            //preference, not a resolution rule. All four must stay distinguishable on the
            //VZ green background.

            if (SearchResults.Contains(offset))
                DrawMark(gr, destRect, scale, Color.FromArgb(128, 255, 255, 50), Color.FromArgb(128, 255, 255, 200));
            else if (PointerResults.Contains(offset))
                DrawMark(gr, destRect, scale, Color.FromArgb(128, 90, 140, 255), Color.FromArgb(128, 255, 150, 200));
            else if (StringResults.Contains(offset))
                DrawMark(gr, destRect, scale, Color.FromArgb(128, 60, 200, 120), Color.FromArgb(128, 150, 255, 170));
            else if (FollowResults.Contains(offset))
                DrawMark(gr, destRect, scale, Color.FromArgb(128, 255, 80, 255), Color.FromArgb(128, 255, 60, 220));
        }

        //The box a marked cell gets. The geometry is here rather than in each caller, because the
        //two kinds of mark have to sit in the same place to be comparable.
        private void DrawMark(Graphics gr, Rectangle destRect, int scale, Color borderColor, Color highlightColor)
        {
            Brush bgBrush = new SolidBrush(highlightColor);
            Pen borderPen = new Pen(borderColor, 1f);
            var fillRect = new Rectangle(destRect.Left, destRect.Top, 8 * scale, 12 * scale);
            var borderRect = new Rectangle(destRect.Left, destRect.Top, 7 * scale, 11 * scale);
            gr.FillRectangle(bgBrush, fillRect);
            gr.DrawRectangle(borderPen, borderRect);
        }
    }
}
