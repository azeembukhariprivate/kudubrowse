// Windows icon files (.ico) for site apps' shortcuts: each size kept as a PNG picture inside, which Windows reads
// since Vista.
// lang.py: only Lang.T texts
using System;
using System.Collections.Generic;
using System.IO;

namespace Kudubrowse.Core
{
    public static class IconFile
    {
        /// <summary>Writes an icon file holding PNG pictures of these sizes (square, 1 to 256 pixels).</summary>
        public static byte[] FromPngs(IReadOnlyList<(int Size, byte[] Png)> pictures)
        {
            if (pictures == null || pictures.Count == 0) throw new ArgumentException("No pictures");
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((ushort)0); // reserved
                w.Write((ushort)1); // an icon
                w.Write((ushort)pictures.Count);
                var offset = 6 + 16 * pictures.Count;
                foreach (var (size, png) in pictures)
                {
                    if (size < 1 || size > 256) throw new ArgumentOutOfRangeException(nameof(pictures));
                    w.Write((byte)(size == 256 ? 0 : size)); // width (0 means 256)
                    w.Write((byte)(size == 256 ? 0 : size)); // height
                    w.Write((byte)0); // no palette
                    w.Write((byte)0); // reserved
                    w.Write((ushort)1); // colour planes
                    w.Write((ushort)32); // bits per pixel
                    w.Write(png.Length);
                    w.Write(offset);
                    offset += png.Length;
                }
                foreach (var (_, png) in pictures) w.Write(png);
                w.Flush();
                return ms.ToArray();
            }
        }

        /// <summary>The sizes in an icon file, or null when it isn't one.</summary>
        public static List<int> Sizes(byte[] ico)
        {
            if (ico == null || ico.Length < 6 || BitConverter.ToUInt16(ico, 0) != 0 || BitConverter.ToUInt16(ico, 2) != 1) return null;
            var count = BitConverter.ToUInt16(ico, 4);
            if (ico.Length < 6 + 16 * count) return null;
            var sizes = new List<int>();
            for (var i = 0; i < count; i++)
            {
                var entry = 6 + 16 * i;
                var length = BitConverter.ToInt32(ico, entry + 8);
                var at = BitConverter.ToInt32(ico, entry + 12);
                if (length <= 0 || at < 6 + 16 * count || (long)at + length > ico.Length) return null;
                sizes.Add(ico[entry] == 0 ? 256 : ico[entry]);
            }
            return sizes;
        }
    }
}
