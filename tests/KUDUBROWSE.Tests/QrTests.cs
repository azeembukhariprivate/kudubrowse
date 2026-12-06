// The tests for the QR code a page's address is shown as: codes the same, square for square, as another QR maker's
// (python-qrcode 8, level M, byte mode, the same mask), the size chosen, the corner squares, and which pages can be sent.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Kudubrowse.Core;

namespace Kudubrowse.Tests
{
    public static class QrTests
    {
        /// <summary>Runs these tests.</summary>
        public static void Run(Action<string, Action> test)
        {
            test("QR codes: the same squares as another QR maker's, in small, middle and big sizes", SameAsAnotherMaker);
            test("QR codes: the smallest size that fits, the corner squares, and too long refused", Sizes);
            test("QR codes: only web pages can be sent to a phone; addresses at home are noticed", WhatCanBeSent);
        }

        private static void Equal<T>(T expected, T actual, string what)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what}: expected \"{expected}\", got \"{actual}\"");
        }

        private static void Check(bool condition, string what)
        {
            if (!condition) throw new Exception(what);
        }

        /// <summary>The squares as rows of # and ., joined by /.</summary>
        private static string Rows(QrCode code)
        {
            var text = new StringBuilder();
            for (var y = 0; y < code.Size; y++)
            {
                if (y > 0) text.Append('/');
                for (var x = 0; x < code.Size; x++) text.Append(code[x, y] ? '#' : '.');
            }
            return text.ToString();
        }

        private static string Sha256(string text)
        {
            using (var sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(text)).Select(b => b.ToString("x2")));
        }

        private static void SameAsAnotherMaker()
        {
            // Checked against python-qrcode: every version from 1 to 40 and every mask matched; three are kept here.
            var small = "https://example.com/";
            var middle = "https://example.com/" + string.Concat(Enumerable.Range(0, 200).Select(i => (char)('a' + i % 26))) + "?q=kudu&lang=മലയാളം";
            var big = "https://example.com/" + string.Concat(Enumerable.Range(0, 1000).Select(i => (char)('0' + i % 10)));
            foreach (var (text, mask, version, sha) in new[]
            {
                (small, 2, 2, "115b8415509a9ff0fc0e65ba9419ad2560a8c83082002756a34dd8c0615df8ee"),
                (middle, 5, 11, "67d1f10c80b2bcec081053d015ed0bddbb0ed7f17b51b4af49dc8fd7d6b22caf"),
                (big, 7, 26, "8c318bc15bd061561d7d01a8c1f7651193e1a6730e9574f01b658d31846ce6e0")
            })
            {
                var code = QrCode.Make(text, mask);
                Equal(version, code.Version, "the size for " + Encoding.UTF8.GetByteCount(text) + " bytes");
                Equal(version * 4 + 17, code.Size, "squares on a side");
                Equal(mask, code.Mask, "the mask asked for");
                Equal(sha, Sha256(Rows(code)), "the squares of version " + version);
            }
        }

        private static void Sizes()
        {
            Equal(1, QrCode.Make("https://kd.app").Version, "14 bytes fit the smallest");
            Equal(2, QrCode.Make("https://kd.app/").Version, "15 don't");
            Equal(40, QrCode.Make(new string('a', QrCode.MostBytes)).Version, "the most a code holds");
            Equal(null, QrCode.Make(new string('a', QrCode.MostBytes + 1)), "one more is too long");
            Equal(null, QrCode.Make(new string('é', QrCode.MostBytes / 2 + 1)), "counted in bytes, not letters");

            var code = QrCode.Make("https://example.com/a/page?with=words");
            Check(code.Mask >= 0 && code.Mask <= 7, "a mask is chosen");
            foreach (var (cx, cy) in new[] { (3, 3), (code.Size - 4, 3), (3, code.Size - 4) })
                for (var dy = -3; dy <= 3; dy++)
                    for (var dx = -3; dx <= 3; dx++)
                    {
                        var ring = Math.Max(Math.Abs(dx), Math.Abs(dy));
                        Equal(ring != 2, code[cx + dx, cy + dy], $"the corner square at {cx + dx},{cy + dy}");
                    }
            Check(code[8, code.Size - 8], "the dark square that's always there");
            Check(Rows(code) != Rows(QrCode.Make("https://example.com/a/page?with=wordz")), "a different address, a different code");
        }

        private static void WhatCanBeSent()
        {
            Equal("https://example.com/a?b=1#c", QrCode.AddressFor("https://example.com/a?b=1#c"), "a web page, as it is");
            Equal("http://example.com/", QrCode.AddressFor("http://example.com"), "an http page");
            Equal(null, QrCode.AddressFor("file:///C:/Users/me/page.html"), "a file on this PC");
            Equal(null, QrCode.AddressFor("about:blank"), "an empty tab");
            Equal(null, QrCode.AddressFor("edge://settings"), "the browser's own pages");
            Equal(null, QrCode.AddressFor(null), "nothing");
            Check(QrCode.IsLocalAddress("http://192.168.1.1/"), "a router");
            Check(QrCode.IsLocalAddress("http://localhost:8080/"), "this PC");
            Check(QrCode.IsLocalAddress("http://nas/"), "a name with no dot");
            Check(QrCode.IsLocalAddress("http://10.0.0.5/"), "another home address");
            Check(!QrCode.IsLocalAddress("https://example.com/"), "a site on the internet");
            Check(!QrCode.IsLocalAddress("https://8.8.8.8/"), "an internet address by number");
        }
    }
}
