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

        public void PostRender(int x, int y, int offset, int scale, byte c, Rectangle destRect, Graphics gr)
        {
            //Two kinds of mark: what a search found, and where the machine is.

            if (SearchResults.Contains(offset))
                DrawMark(gr, destRect, scale, Color.FromArgb(128, 255, 255, 50), Color.FromArgb(128, 255, 255, 200));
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
