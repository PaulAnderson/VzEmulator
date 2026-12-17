using System;

namespace VzEmulator.Debugger
{
    //What the drive has been doing to each sector: how many reads and writes it has seen,
    //and when each last happened. The drive watcher feeds this from the drive's own read
    //and write events; the rings read it live to paint a sector's activity - a glow that
    //fades over a second and a half after the last access, or a cumulative heat that only
    //ever rises.
    public class SectorActivityTracker
    {
        //How long a sector's glow lingers after its last read or write.
        public const int GlowMs = 1500;

        private int sectorsPerTrack;
        private int[] reads;
        private int[] writes;
        private int[] lastReadTicks;
        private int[] lastWriteTicks;
        private int maxHeat;

        //The medium's geometry, so everything can be indexed track * sectorsPerTrack + slot.
        //A resize starts the medium's whole history cold: the watcher calls this on every
        //path where the disk underneath changes, and a fresh array is a clean one.
        public void Resize(int tracks, int sectorsPerTrack)
        {
            this.sectorsPerTrack = sectorsPerTrack;
            int size = Math.Max(0, tracks * sectorsPerTrack);
            reads = new int[size];
            writes = new int[size];
            lastReadTicks = new int[size];
            lastWriteTicks = new int[size];
            maxHeat = 0;
        }

        public void RecordRead(int track, int slot, int ticks)
        {
            int index = IndexOf(track, slot);
            if (index < 0)
                return;
            reads[index]++;
            lastReadTicks[index] = ticks;
            maxHeat = Math.Max(maxHeat, reads[index] + writes[index]);
        }

        public void RecordWrite(int track, int slot, int ticks)
        {
            int index = IndexOf(track, slot);
            if (index < 0)
                return;
            writes[index]++;
            lastWriteTicks[index] = ticks;
            maxHeat = Math.Max(maxHeat, reads[index] + writes[index]);
        }

        //True when any sector has been read or written within the window. A few hundred
        //compares at the watcher's tick rate - negligible, and it keeps the redraw alive
        //for as long as any glow is still fading.
        public bool HasRecentActivity(int nowTicks, int windowMs)
        {
            if (reads == null)
                return false;
            for (int i = 0; i < reads.Length; i++)
            {
                if (reads[i] + writes[i] == 0)
                    continue;
                if (nowTicks - lastReadTicks[i] < windowMs || nowTicks - lastWriteTicks[i] < windowMs)
                    return true;
            }
            return false;
        }

        //How bright a sector's glow is now, 0..255: full at the moment of the access,
        //faded linearly to nothing by GlowMs after it. Subtraction keeps it right through
        //the TickCount wraparound.
        public int GlowAlpha(int track, int slot, int nowTicks, bool isWrite)
        {
            int index = IndexOf(track, slot);
            if (index < 0)
                return 0;
            int last = isWrite ? lastWriteTicks[index] : lastReadTicks[index];
            int age = nowTicks - last;
            if (age < 0 || age >= GlowMs)
                return 0;
            return 255 - 255 * age / GlowMs;
        }

        //How much the drive has done to a sector, reads and writes together.
        public int HeatOf(int track, int slot)
        {
            int index = IndexOf(track, slot);
            return index < 0 ? 0 : reads[index] + writes[index];
        }

        //The hottest sector seen since the last reset - the top of the heat ramp.
        public int MaxHeat
        {
            get { return maxHeat; }
        }

        //The flat index for a track and slot, or -1 when either is outside the geometry
        //(no medium mounted yet, or a stray event).
        private int IndexOf(int track, int slot)
        {
            if (reads == null || track < 0 || slot < 0 || slot >= sectorsPerTrack)
                return -1;
            int index = track * sectorsPerTrack + slot;
            return index >= 0 && index < reads.Length ? index : -1;
        }
    }
}