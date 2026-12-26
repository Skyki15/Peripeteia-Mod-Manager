using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;

namespace PeripeteiaModManager
{
    /// <summary>A mod's picture in the list. Animated GIFs play, as they do on ModDB.</summary>
    sealed class Picture
    {
        const int EnoughWidth = 160, EnoughHeight = 120;    // twice the size in the list, for screens with large text
        const int FrameTimes = 0x5100;                      // how long each frame of a GIF stays, in hundredths of a second

        readonly Bitmap source;
        readonly Bitmap canvas;                             // the current frame, large pictures are made smaller here
        readonly int[] ends;                                // when each frame ends, in milliseconds. null when it doesn't move
        int frame;

        public WriteableBitmap Shown { get; }
        public bool Moves { get; private set; }

        /// <param name="address">On ModDB, or a file on this PC.</param>
        /// <returns>null when it can't be had. The list shows the mod's initials then.</returns>
        public static async Task<Picture> Load(string address)
        {
            try
            {
                var file = Pictures.IsAddress(address) ? await Pictures.Get(address) : address;
                return new Picture(await Task.Run(() => new Bitmap(file)));
            }
            catch (Exception e)
            {
                Store.Log($"Picture {address}: {e.Message}");
                return null;
            }
        }

        Picture(Bitmap source)
        {
            this.source = source;
            double scale = Math.Min(1, Math.Max((double)EnoughWidth / source.Width, (double)EnoughHeight / source.Height));
            canvas = new Bitmap(Math.Max(1, (int)(source.Width * scale)), Math.Max(1, (int)(source.Height * scale)), PixelFormat.Format32bppPArgb);
            Shown = new WriteableBitmap(canvas.Width, canvas.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null);
            Draw();

            int frames = source.FrameDimensionsList.Contains(FrameDimension.Time.Guid) ? source.GetFrameCount(FrameDimension.Time) : 1;
            if (frames < 2 || !source.PropertyIdList.Contains(FrameTimes)) return;
            var times = source.GetPropertyItem(FrameTimes).Value;
            int end = 0;
            // like browsers do: "no time at all" means a tenth of a second
            ends = Enumerable.Range(0, frames).Select(i => BitConverter.ToInt32(times, i * 4)).Select(t => end += t < 2 ? 100 : t * 10).ToArray();
            Moves = true;
        }

        /// <summary>Shows the frame that belongs to this moment.</summary>
        public void Show(TimeSpan moment)
        {
            int time = (int)(moment.TotalMilliseconds % ends.Last());
            int now = Array.FindIndex(ends, end => end > time);
            if (now == frame) return;
            frame = now;
            try
            {
                source.SelectActiveFrame(FrameDimension.Time, frame);
                Draw();
            }
            catch (Exception e) when (e is ExternalException || e is ArgumentException || e is OutOfMemoryException)
            {
                Moves = false;      // a damaged GIF stays on its last good frame
            }
        }

        void Draw()
        {
            // This detour is needed: read directly, the frames of a GIF come with dithered colours.
            using (var graphics = Graphics.FromImage(canvas))
            {
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.InterpolationMode = canvas.Size == source.Size ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                graphics.DrawImage(source, 0, 0, canvas.Width, canvas.Height);
            }
            var bits = canvas.LockBits(new Rectangle(0, 0, canvas.Width, canvas.Height), ImageLockMode.ReadOnly, canvas.PixelFormat);
            try { Shown.WritePixels(new Int32Rect(0, 0, bits.Width, bits.Height), bits.Scan0, bits.Stride * bits.Height, bits.Stride); }
            finally { canvas.UnlockBits(bits); }
        }
    }
}
