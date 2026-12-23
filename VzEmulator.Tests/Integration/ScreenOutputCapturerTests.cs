using System.IO;
using System.Linq;
using Xunit;
using VzEmulator;
using VzEmulator.Tests.Support;

namespace VzEmulator.Tests.Integration
{
    //The ScreenOutputCapturer's output-order heuristics, exercised through a real
    //CPU on hand-assembled VRAM harnesses - no ROM needed, so these run everywhere.
    //The harnesses reproduce the two write patterns the heuristics exist for:
    //a clear-screen fill (vz_cls and the kernel's CLS write 512 sequential
    //spaces) followed by new text, and a vz_scroll-style copy-and-redraw of a
    //text-filled screen.
    public class ScreenOutputCapturerTests
    {
        //Runs the harness program on a bare machine (no ROM, no runner) with the
        //capturer attached, for exactly instructionCount instructions, and returns
        //the captured text. The pump is joined by StopAndDrain before the text is
        //read, so no locking is needed.
        private static string RunVramHarness(byte[] program, int instructionCount)
        {
            var machine = new Machine();
            machine.AutoStartCpu = false;
            machine.Setup(program);

            var capturer = new ScreenOutputCapturer(machine, timestamps: false, positions: false);
            capturer.Attach();
            var screen = new StringWriter();
            capturer.StartPump(screen);

            CpuRunHelper.RunInstructions(machine, instructionCount);

            capturer.Detach();
            capturer.StopAndDrain();

            //Without timestamps or positions every captured char formats to itself.
            Assert.Equal(capturer.TextCharsCaptured, screen.ToString().Length);
            return screen.ToString();
        }

        [Trait("Category", Categories.Integration)]
        [Fact]
        public void TextPrintedAfterAClearScreenFill_IsNotEatenByTheScrollHeuristic()
        {
            //Fill VRAM 0x7000..0x71FF with 512 spaces (what vz_cls does), then
            //print "VZ" at the top of the screen - the shape of vzbasic's banner
            //after its clear. Before the fix the space fill left the capture state
            //ending on the last row, so the wrap to address 0 tripped the "likely
            //a scroll" heuristic and swallowed the banner.
            var program = new byte[]
            {
                0x21, 0x00, 0x70,             // 0000: LD HL,0x7000
                0x11, 0x00, 0x02,             // 0003: LD DE,0x0200      (512 cells)
                0x06, 0x20,                   // 0006: LD B,0x20         (space)
                0x70,                         // 0008: LD (HL),B        }
                0x23,                         // 0009: INC HL           }
                0x1B,                         // 000A: DEC DE           } fill loop:
                0x7A,                         // 000B: LD A,D           } 512 x 6 instr
                0xB3,                         // 000C: OR E             } (0xB3=OR E;
                0xC2, 0x08, 0x00,             // 000D: JP NZ,0x0008     }  0xBB would be CP E)
                0x21, 0x00, 0x70,             // 000E: LD HL,0x7000
                0x3E, 0x56,                   // 0011: LD A,'V'
                0x77,                         // 0013: LD (HL),A
                0x23,                         // 0014: INC HL
                0x3E, 0x5A,                   // 0015: LD A,'Z'
                0x77,                         // 0017: LD (HL),A
                0x76                          // 0018: HALT
            };
            //3 setup + 512 * 6 fill + 7 tail = 3082 instructions.
            var text = RunVramHarness(program, 3082);

            Assert.EndsWith("VZ", text);

            //The fill itself still lets the odd-address spaces through (the
            //capture rule that ignores "space after cursor movement" updates no
            //state for even addresses), so 256 + 2 characters.
            Assert.Equal(258, text.Length);
        }

        [Trait("Category", Categories.Integration)]
        [Fact]
        public void ScrollRedrawOfATextScreen_StillSuppressesTheCopiedScreen()
        {
            //Fill the screen with 'A', put a 'Z' at the bottom-right (the state
            //vz_scroll starts from), then replicate the scroll: copy VRAM[i] =
            //VRAM[i+32] for i = 0..479 and fill 480..511 with spaces, and finally
            //print 'B' at address 481 (the first character typed after the scroll;
            //address 480 is deliberately avoided - the capture rule there eats a
            //character written straight after suppressed output, a known quirk).
            var program = new byte[]
            {
                0x21, 0x00, 0x70,             // 0000: LD HL,0x7000
                0x3E, 0x41,                   // 0003: LD A,'A'
                0x06, 0x00,                   // 0005: LD B,0x00
                0x77,                         // 0007: LD (HL),A        }
                0x23,                         // 0008: INC HL           }
                0x05,                         // 0009: DEC B            } fill line 1:
                0xC2, 0x07, 0x00,             // 000A: JP NZ,0x0007     } 256 x 4
                0x06, 0x00,                   // 000D: LD B,0x00
                0x77,                         // 000F: LD (HL),A        }
                0x23,                         // 0010: INC HL           }
                0x05,                         // 0011: DEC B            } fill line 2:
                0xC2, 0x0F, 0x00,             // 0012: JP NZ,0x000F     } 256 x 4
                0x21, 0xFF, 0x71,             // 0015: LD HL,0x71FF     (address 511)
                0x3E, 0x5A,                   // 0018: LD A,'Z'
                0x77,                         // 001A: LD (HL),A
                0x21, 0x00, 0x70,             // 001B: LD HL,0x7000     scroll dest
                0x11, 0x20, 0x70,             // 001E: LD DE,0x7020     scroll src
                0x01, 0xE0, 0x01,             // 0021: LD BC,0x01E0     (480 iterations)
                0x7E,                         // 0024: LD A,(DE)        }
                0x77,                         // 0025: LD (HL),A        }
                0x23,                         // 0026: INC HL           }
                0x13,                         // 0027: INC DE           } copy loop:
                0x0B,                         // 0028: DEC BC           } 480 x 8 instr
                0x78,                         // 0029: LD A,B           }
                0xB1,                         // 002A: OR C             }
                0xC2, 0x24, 0x00,             // 002B: JP NZ,0x0024     }
                0x21, 0xE0, 0x71,             // 002E: LD HL,0x71E0     (address 480)
                0x3E, 0x20,                   // 0031: LD A,0x20
                0x06, 0x20,                   // 0033: LD B,0x20        (32 iterations)
                0x77,                         // 0035: LD (HL),A        }
                0x23,                         // 0036: INC HL           } fill loop:
                0x05,                         // 0037: DEC B            } 32 x 4
                0xC2, 0x35, 0x00,             // 0038: JP NZ,0x0035     }
                0x21, 0xE1, 0x71,             // 003B: LD HL,0x71E1     (address 481)
                0x3E, 0x42,                   // 003E: LD A,'B'
                0x77,                         // 0040: LD (HL),A
                0x76                          // 0041: HALT
            };
            //3 + 1024 + 1 + 1024 + 3 + 3 + 3 + 3840 + 3 + 128 + 4 = 6033 instructions.
            var text = RunVramHarness(program, 6033);

            //The 'A' fill is captured once; the scroll's 480 copied 'A's must not
            //reach the screen text (that would make 992), and the post-scroll 'B'
            //must survive the suppression window.
            Assert.Equal(512, text.Count(ch => ch == 'A'));
            Assert.Equal(1, text.Count(ch => ch == 'Z'));
            Assert.EndsWith("B", text);
        }
    }
}