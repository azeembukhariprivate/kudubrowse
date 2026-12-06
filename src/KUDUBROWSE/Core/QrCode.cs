// QR codes made on this PC: a page's address as the squares a phone's camera reads. Nothing is sent anywhere; the code
// is worked out here, following the published QR code standard (ISO/IEC 18004): the text as bytes (UTF-8), the middle
// level of error correction (M, about 15% of the code can be damaged), the smallest size it fits in, and the mask
// that leaves the fewest confusing patterns.
// lang.py: only Lang.T texts
using System;
using System.Collections.Generic;
using System.Text;

namespace Kudubrowse.Core
{
    public sealed class QrCode
    {
        /// <summary>Added to the page's name for the saved picture ("News (QR code).png"); file names stay in English.</summary>
        public const string PictureSuffix = " (QR code).png";

        /// <summary>The most bytes a code can hold (version 40 at level M).</summary>
        public const int MostBytes = 2331;

        /// <summary>Squares on each side (21 for version 1, up to 177).</summary>
        public int Size { get; }
        /// <summary>The version (1 to 40): how big it is.</summary>
        public int Version { get; }
        /// <summary>The mask used (0 to 7).</summary>
        public int Mask { get; }

        /// <summary>Dark squares, [y, x].</summary>
        private readonly bool[,] _dark;
        /// <summary>Squares that belong to the fixed patterns, not the data.</summary>
        private readonly bool[,] _fixed;

        /// <summary>True when the square at column x, row y is dark.</summary>
        public bool this[int x, int y] => _dark[y, x];

        /// <summary>
        /// The code for a text, or null when it's too long for any QR code. A mask from 0 to 7 can be asked for (the
        /// tests do); otherwise the best one is chosen.
        /// </summary>
        public static QrCode Make(string text, int mask = -1)
        {
            var data = Encoding.UTF8.GetBytes(text ?? string.Empty);
            for (var version = 1; version <= 40; version++)
            {
                var countBits = version <= 9 ? 8 : 16;
                if (data.Length >= 1 << countBits) continue;
                if (4 + countBits + data.Length * 8 <= DataCodewords(version) * 8)
                    return new QrCode(version, data, mask);
            }
            return null;
        }

        private QrCode(int version, byte[] data, int mask)
        {
            Version = version;
            Size = version * 4 + 17;
            _dark = new bool[Size, Size];
            _fixed = new bool[Size, Size];
            DrawFixedPatterns();
            PlaceData(AddErrorCorrection(Codewords(data)));
            if (mask < 0)
            {
                // Each mask tried; the one with the lowest penalty kept.
                var best = int.MaxValue;
                for (var m = 0; m < 8; m++)
                {
                    ApplyMask(m);
                    DrawFormat(m);
                    var penalty = Penalty();
                    if (penalty < best)
                    {
                        best = penalty;
                        mask = m;
                    }
                    ApplyMask(m); // the mask is its own undo
                }
            }
            Mask = mask;
            ApplyMask(mask);
            DrawFormat(mask);
        }

        // ---- Sizes (level M) ------------------------------------------------------------------------------------------

        /// <summary>Error correction bytes in each block, by version (level M).</summary>
        private static readonly int[] EccPerBlock =
        {
            -1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26,
            26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28
        };

        /// <summary>Blocks, by version (level M).</summary>
        private static readonly int[] Blocks =
        {
            -1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16,
            17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49
        };

        /// <summary>Squares left for data and error correction once the fixed patterns are drawn.</summary>
        private static int DataSquares(int version)
        {
            var result = (16 * version + 128) * version + 64;
            if (version >= 2)
            {
                var aligns = version / 7 + 2;
                result -= (25 * aligns - 10) * aligns - 55;
                if (version >= 7) result -= 36;
            }
            return result;
        }

        /// <summary>Bytes of data a version holds (level M).</summary>
        private static int DataCodewords(int version) => DataSquares(version) / 8 - EccPerBlock[version] * Blocks[version];

        // ---- Data ------------------------------------------------------------------------------------------------------

        /// <summary>The data bytes: byte mode, the count, the text, an end mark and filler.</summary>
        private byte[] Codewords(byte[] data)
        {
            var capacity = DataCodewords(Version) * 8;
            var bits = new List<bool>(capacity);
            void Put(int value, int count)
            {
                for (var i = count - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0);
            }
            Put(0b0100, 4);
            Put(data.Length, Version <= 9 ? 8 : 16);
            foreach (var b in data) Put(b, 8);
            Put(0, Math.Min(4, capacity - bits.Count));
            Put(0, (8 - bits.Count % 8) % 8);
            for (var pad = 0xEC; bits.Count < capacity; pad ^= 0xEC ^ 0x11) Put(pad, 8);
            var bytes = new byte[bits.Count / 8];
            for (var i = 0; i < bits.Count; i++)
                if (bits[i]) bytes[i >> 3] |= (byte)(0x80 >> (i & 7));
            return bytes;
        }

        /// <summary>The data split into blocks, each given its error correction, then woven together.</summary>
        private byte[] AddErrorCorrection(byte[] data)
        {
            var blocks = Blocks[Version];
            var ecc = EccPerBlock[Version];
            var raw = DataSquares(Version) / 8;
            var shortBlocks = blocks - raw % blocks;
            var shortLength = raw / blocks;
            var divisor = Generator(ecc);
            var parts = new List<(byte[] Data, byte[] Ecc)>();
            for (int i = 0, at = 0; i < blocks; i++)
            {
                var length = shortLength - ecc + (i < shortBlocks ? 0 : 1);
                var part = new byte[length];
                Array.Copy(data, at, part, 0, length);
                at += length;
                parts.Add((part, Remainder(part, divisor)));
            }
            var result = new List<byte>(raw);
            for (var i = 0; i <= shortLength - ecc; i++)
                foreach (var p in parts)
                    if (i < p.Data.Length) result.Add(p.Data[i]);
            for (var i = 0; i < ecc; i++)
                foreach (var p in parts)
                    result.Add(p.Ecc[i]);
            return result.ToArray();
        }

        /// <summary>Multiplies two numbers in the field of 256 the standard uses (x^8 + x^4 + x^3 + x^2 + 1).</summary>
        private static int Times(int x, int y)
        {
            var z = 0;
            for (var i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return z;
        }

        /// <summary>The Reed-Solomon generator of a degree (its first, always 1, left out).</summary>
        private static int[] Generator(int degree)
        {
            var result = new int[degree];
            result[degree - 1] = 1;
            var root = 1;
            for (var i = 0; i < degree; i++)
            {
                for (var j = 0; j < degree; j++)
                {
                    result[j] = Times(result[j], root);
                    if (j + 1 < degree) result[j] ^= result[j + 1];
                }
                root = Times(root, 0x02);
            }
            return result;
        }

        /// <summary>The error correction bytes of a block: what's left after dividing by the generator.</summary>
        private static byte[] Remainder(byte[] data, int[] divisor)
        {
            var result = new int[divisor.Length];
            foreach (var b in data)
            {
                var factor = b ^ result[0];
                Array.Copy(result, 1, result, 0, result.Length - 1);
                result[result.Length - 1] = 0;
                for (var i = 0; i < result.Length; i++) result[i] ^= Times(divisor[i], factor);
            }
            var bytes = new byte[result.Length];
            for (var i = 0; i < result.Length; i++) bytes[i] = (byte)result[i];
            return bytes;
        }

        // ---- Drawing ---------------------------------------------------------------------------------------------------

        /// <summary>Sets a fixed square.</summary>
        private void Fixed(int x, int y, bool dark)
        {
            _dark[y, x] = dark;
            _fixed[y, x] = true;
        }

        /// <summary>The finder squares in three corners, the timing lines, the alignment squares and the version.</summary>
        private void DrawFixedPatterns()
        {
            for (var i = 0; i < Size; i++)
            {
                Fixed(6, i, i % 2 == 0);
                Fixed(i, 6, i % 2 == 0);
            }
            DrawFinder(3, 3);
            DrawFinder(Size - 4, 3);
            DrawFinder(3, Size - 4);
            var places = AlignmentPlaces();
            var last = places.Length - 1;
            for (var i = 0; i < places.Length; i++)
                for (var j = 0; j < places.Length; j++)
                    if (!(i == 0 && j == 0 || i == 0 && j == last || i == last && j == 0))
                        DrawAlignment(places[i], places[j]);
            DrawFormat(0); // keeps the format squares out of the data; drawn again with the real mask
            if (Version >= 7)
            {
                var rem = Version;
                for (var i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
                var bits = (Version << 12) | rem;
                for (var i = 0; i < 18; i++)
                {
                    var dark = ((bits >> i) & 1) != 0;
                    int a = Size - 11 + i % 3, b = i / 3;
                    Fixed(a, b, dark);
                    Fixed(b, a, dark);
                }
            }
        }

        /// <summary>A finder square with its light edge, centred on (x, y).</summary>
        private void DrawFinder(int x, int y)
        {
            for (var dy = -4; dy <= 4; dy++)
                for (var dx = -4; dx <= 4; dx++)
                {
                    int xx = x + dx, yy = y + dy;
                    if (xx < 0 || xx >= Size || yy < 0 || yy >= Size) continue;
                    var ring = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    Fixed(xx, yy, ring != 2 && ring != 4);
                }
        }

        /// <summary>An alignment square centred on (x, y).</summary>
        private void DrawAlignment(int x, int y)
        {
            for (var dy = -2; dy <= 2; dy++)
                for (var dx = -2; dx <= 2; dx++)
                    Fixed(x + dx, y + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
        }

        /// <summary>Where the alignment squares' centres go along each side.</summary>
        private int[] AlignmentPlaces()
        {
            if (Version == 1) return new int[0];
            var count = Version / 7 + 2;
            var step = Version == 32 ? 26 : (Version * 4 + count * 2 + 1) / (count * 2 - 2) * 2;
            var result = new int[count];
            result[0] = 6;
            for (int i = count - 1, at = Size - 7; i >= 1; i--, at -= step) result[i] = at;
            return result;
        }

        /// <summary>The two copies of the level and mask, and the one dark square that's always there.</summary>
        private void DrawFormat(int mask)
        {
            var data = 0 << 3 | mask; // level M is 00
            var rem = data;
            for (var i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            var bits = (data << 10 | rem) ^ 0x5412;
            bool Bit(int i) => ((bits >> i) & 1) != 0;
            for (var i = 0; i <= 5; i++) Fixed(8, i, Bit(i));
            Fixed(8, 7, Bit(6));
            Fixed(8, 8, Bit(7));
            Fixed(7, 8, Bit(8));
            for (var i = 9; i < 15; i++) Fixed(14 - i, 8, Bit(i));
            for (var i = 0; i < 8; i++) Fixed(Size - 1 - i, 8, Bit(i));
            for (var i = 8; i < 15; i++) Fixed(8, Size - 15 + i, Bit(i));
            Fixed(8, Size - 8, true);
        }

        /// <summary>The bytes put into the free squares, two columns at a time, up and down from the bottom right.</summary>
        private void PlaceData(byte[] data)
        {
            var i = 0;
            for (var right = Size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5; // the timing line is stepped over
                for (var vert = 0; vert < Size; vert++)
                    for (var j = 0; j < 2; j++)
                    {
                        var x = right - j;
                        var upward = ((right + 1) & 2) == 0;
                        var y = upward ? Size - 1 - vert : vert;
                        if (_fixed[y, x] || i >= data.Length * 8) continue;
                        _dark[y, x] = ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                        i++;
                    }
            }
        }

        /// <summary>Flips the data squares a mask picks.</summary>
        private void ApplyMask(int mask)
        {
            for (var y = 0; y < Size; y++)
                for (var x = 0; x < Size; x++)
                {
                    if (_fixed[y, x]) continue;
                    bool flip;
                    switch (mask)
                    {
                        case 0: flip = (x + y) % 2 == 0; break;
                        case 1: flip = y % 2 == 0; break;
                        case 2: flip = x % 3 == 0; break;
                        case 3: flip = (x + y) % 3 == 0; break;
                        case 4: flip = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: flip = x * y % 2 + x * y % 3 == 0; break;
                        case 6: flip = (x * y % 2 + x * y % 3) % 2 == 0; break;
                        default: flip = ((x + y) % 2 + x * y % 3) % 2 == 0; break;
                    }
                    if (flip) _dark[y, x] = !_dark[y, x];
                }
        }

        /// <summary>The standard's penalty: long runs, 2×2 blocks, look-alikes of the finder, and too much of one colour.</summary>
        private int Penalty()
        {
            var penalty = 0;
            for (var pass = 0; pass < 2; pass++)
                for (var a = 0; a < Size; a++)
                {
                    bool At(int b) => pass == 0 ? _dark[a, b] : _dark[b, a];
                    var run = 1;
                    for (var b = 1; b <= Size; b++)
                    {
                        if (b < Size && At(b) == At(b - 1))
                        {
                            run++;
                            continue;
                        }
                        if (run >= 5) penalty += run - 2;
                        run = 1;
                    }
                    // dark-light-dark×3-light-dark, with four light squares (or the edge) on one side
                    for (var b = 0; b + 7 <= Size; b++)
                    {
                        if (!(At(b) && !At(b + 1) && At(b + 2) && At(b + 3) && At(b + 4) && !At(b + 5) && At(b + 6))) continue;
                        bool LightRun(int from, int to)
                        {
                            for (var c = from; c < to; c++)
                                if (c >= 0 && c < Size && At(c)) return false;
                            return true;
                        }
                        if (LightRun(b - 4, b) || LightRun(b + 7, b + 11)) penalty += 40;
                    }
                }
            var dark = 0;
            for (var y = 0; y < Size; y++)
                for (var x = 0; x < Size; x++)
                {
                    if (_dark[y, x]) dark++;
                    if (x + 1 < Size && y + 1 < Size && _dark[y, x] == _dark[y, x + 1] && _dark[y, x] == _dark[y + 1, x] &&
                        _dark[y, x] == _dark[y + 1, x + 1]) penalty += 3;
                }
            var total = Size * Size;
            penalty += (int)(Math.Ceiling(Math.Abs(dark * 20 - total * 10) / (double)total) - 1) * 10;
            return penalty;
        }

        // ---- What can be sent ----------------------------------------------------------------------------------------

        /// <summary>
        /// The address to put in a code for a page, or null when it isn't one a phone could open (only http and https
        /// pages; files on this PC and the browser's own pages aren't).
        /// </summary>
        public static string AddressFor(string url)
        {
            if (!Uri.TryCreate(url ?? string.Empty, UriKind.Absolute, out var uri)) return null;
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
            return uri.AbsoluteUri;
        }

        /// <summary>
        /// True for an address only this PC or its own network can reach (localhost, 192.168.x.x and the like), so a
        /// phone may not open it unless it's on the same network.
        /// </summary>
        public static bool IsLocalAddress(string url)
        {
            if (!Uri.TryCreate(url ?? string.Empty, UriKind.Absolute, out var uri)) return false;
            var host = uri.Host.ToLowerInvariant();
            if (uri.IsLoopback || host == "localhost" || host.EndsWith(".local") || host.EndsWith(".lan") || !host.Contains(".")) return true;
            if (System.Net.IPAddress.TryParse(host.Trim('[', ']'), out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            {
                var b = ip.GetAddressBytes();
                return b[0] == 10 || b[0] == 172 && b[1] >= 16 && b[1] <= 31 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254;
            }
            return false;
        }
    }
}
