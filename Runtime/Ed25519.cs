using System;
using System.Linq;
using System.Security.Cryptography;

namespace CCStudios.CCLicenses
{
    /// <summary>
    /// Ed25519 signatures (RFC 8032), following the public domain code of TweetNaCl. It is here so the package
    /// does not need any library. A number of the field is an array of 16 limbs of 16 bits.
    /// </summary>
    internal static class Ed25519
    {
        private static readonly long[] Zero = new long[16];
        private static readonly long[] One = { 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        private static readonly long[] D = { 0x78a3, 0x1359, 0x4dca, 0x75eb, 0xd8ab, 0x4141, 0x0a4d, 0x0070, 0xe898, 0x7779, 0x4079, 0x8cc7, 0xfe73, 0x2b6f, 0x6cee, 0x5203 };
        private static readonly long[] D2 = { 0xf159, 0x26b2, 0x9b94, 0xebd6, 0xb156, 0x8283, 0x149a, 0x00e0, 0xd130, 0xeef3, 0x80f2, 0x198e, 0xfce7, 0x56df, 0xd9dc, 0x2406 };
        private static readonly long[] SqrtM1 = { 0xa0b0, 0x4a0e, 0x1b27, 0xc4ee, 0xe478, 0xad2f, 0x1806, 0x2f43, 0xd7a7, 0x3dfb, 0x0099, 0x2b4d, 0xdf0b, 0x4fc1, 0x2480, 0x2b83 };
        private static readonly long[] BaseX = { 0xd51a, 0x8f25, 0x2d60, 0xc956, 0xa7b2, 0x9525, 0xc760, 0x692c, 0xdc5c, 0xfdd6, 0xe231, 0xc0a4, 0x53fe, 0xcd6e, 0x36d3, 0x2169 };
        private static readonly long[] BaseY = { 0x6658, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666 };
        /// <summary>The order of the group, byte by byte.</summary>
        private static readonly long[] L = { 0xed, 0xd3, 0xf5, 0x5c, 0x1a, 0x63, 0x12, 0x58, 0xd6, 0x9c, 0xf7, 0xa2, 0xde, 0xf9, 0xde, 0x14, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x10 };

        /// <summary>The key pair of a session.</summary>
        public sealed class KeyPair
        {
            private readonly byte[] _scalar;
            private readonly byte[] _prefix;
            public readonly byte[] PublicKey;

            public KeyPair()
            {
                var seed = new byte[32];
                using (var random = RandomNumberGenerator.Create()) random.GetBytes(seed);
                var hash = Hash(seed);
                _scalar = hash.Take(32).ToArray();
                _prefix = hash.Skip(32).ToArray();
                _scalar[0] &= 248;
                _scalar[31] = (byte)((_scalar[31] & 127) | 64);
                PublicKey = Pack(ScaleBase(_scalar));
            }

            public byte[] Sign(byte[] message)
            {
                var r = Reduce(Hash(_prefix, message).Select(b => (long)b).ToArray());
                var point = Pack(ScaleBase(r));
                var h = Reduce(Hash(point, PublicKey, message).Select(b => (long)b).ToArray());
                var sum = new long[64];
                for (var i = 0; i < 32; i++) sum[i] = r[i];
                for (var i = 0; i < 32; i++)
                    for (var j = 0; j < 32; j++) sum[i + j] += h[i] * (long)_scalar[j];
                return point.Concat(Reduce(sum)).ToArray();
            }
        }

        public static bool Verify(byte[] signature, byte[] message, byte[] publicKey)
        {
            if (signature.Length != 64 || publicKey.Length != 32) return false;
            var key = UnpackNegative(publicKey);
            if (key == null) return false;
            var r = signature.Take(32).ToArray();
            var h = Reduce(Hash(r, publicKey, message).Select(b => (long)b).ToArray());
            var point = Scale(key, h);
            Add(point, ScaleBase(signature.Skip(32).ToArray()));
            return Pack(point).SequenceEqual(r);
        }

        private static byte[] Hash(params byte[][] parts)
        {
            using (var sha = SHA512.Create()) return sha.ComputeHash(parts.SelectMany(part => part).ToArray());
        }

        // ---- Numbers of the field ----------------------------------------------------------------

        private static void Carry(long[] a)
        {
            for (var i = 0; i < 16; i++)
            {
                var over = a[i] >> 16;
                a[i] -= over << 16;
                if (i < 15) a[i + 1] += over;
                else a[0] += 38 * over;
            }
        }

        private static long[] Plus(long[] a, long[] b)
        {
            var result = new long[16];
            for (var i = 0; i < 16; i++) result[i] = a[i] + b[i];
            return result;
        }

        private static long[] Minus(long[] a, long[] b)
        {
            var result = new long[16];
            for (var i = 0; i < 16; i++) result[i] = a[i] - b[i];
            return result;
        }

        private static long[] Times(long[] a, long[] b)
        {
            var all = new long[31];
            for (var i = 0; i < 16; i++)
                for (var j = 0; j < 16; j++) all[i + j] += a[i] * b[j];
            var result = new long[16];
            for (var i = 0; i < 16; i++) result[i] = all[i] + (i < 15 ? 38 * all[i + 16] : 0);
            Carry(result);
            Carry(result);
            return result;
        }

        /// <summary>The two powers that are needed: for 1/a and for square roots.</summary>
        private static long[] Power(long[] a, int bits, int skip, int skipToo)
        {
            var result = a;
            for (var i = bits; i >= 0; i--)
            {
                result = Times(result, result);
                if (i != skip && i != skipToo) result = Times(result, a);
            }
            return result;
        }

        private static byte[] PackNumber(long[] a)
        {
            var t = (long[])a.Clone();
            Carry(t);
            Carry(t);
            Carry(t);
            for (var round = 0; round < 2; round++)
            {
                var m = new long[16];
                m[0] = t[0] - 0xffed;
                for (var i = 1; i < 16; i++)
                {
                    m[i] = t[i] - (i == 15 ? 0x7fff : 0xffff) - ((m[i - 1] >> 16) & 1);
                    m[i - 1] &= 0xffff;
                }
                if (((m[15] >> 16) & 1) == 0) t = m;
            }
            var bytes = new byte[32];
            for (var i = 0; i < 16; i++)
            {
                bytes[2 * i] = (byte)t[i];
                bytes[2 * i + 1] = (byte)(t[i] >> 8);
            }
            return bytes;
        }

        // ---- Points: 4 numbers ---------------------------------------------------------------------

        private static void Add(long[][] p, long[][] q)
        {
            var a = Times(Minus(p[1], p[0]), Minus(q[1], q[0]));
            var b = Times(Plus(p[0], p[1]), Plus(q[0], q[1]));
            var c = Times(Times(p[3], q[3]), D2);
            var d = Times(p[2], q[2]);
            d = Plus(d, d);
            long[] e = Minus(b, a), f = Minus(d, c), g = Plus(d, c), h = Plus(b, a);
            p[0] = Times(e, f);
            p[1] = Times(h, g);
            p[2] = Times(g, f);
            p[3] = Times(e, h);
        }

        private static long[][] Scale(long[][] point, byte[] scalar)
        {
            var result = new[] { Zero, One, One, Zero };
            for (var i = 255; i >= 0; i--)
            {
                var bit = (scalar[i / 8] >> (i & 7)) & 1;
                var first = bit == 0 ? result : point;
                var second = bit == 0 ? point : result;
                Add(second, first);
                Add(first, (long[][])first.Clone());
                result = bit == 0 ? first : second;
                point = bit == 0 ? second : first;
            }
            return result;
        }

        private static long[][] ScaleBase(byte[] scalar) => Scale(new[] { BaseX, BaseY, One, Times(BaseX, BaseY) }, scalar);

        private static byte[] Pack(long[][] point)
        {
            var inverse = Power(point[2], 253, 2, 4);
            var bytes = PackNumber(Times(point[1], inverse));
            bytes[31] ^= (byte)((PackNumber(Times(point[0], inverse))[0] & 1) << 7);
            return bytes;
        }

        /// <summary>The point with the opposite sign, or null if the bytes are not a point.</summary>
        private static long[][] UnpackNegative(byte[] bytes)
        {
            var y = new long[16];
            for (var i = 0; i < 16; i++) y[i] = bytes[2 * i] + ((long)bytes[2 * i + 1] << 8);
            y[15] &= 0x7fff;
            var square = Times(y, y);
            long[] top = Minus(square, One), bottom = Plus(Times(square, D), One);
            var bottom2 = Times(bottom, bottom);
            var bottom6 = Times(Times(bottom2, bottom2), bottom2);
            var x = Power(Times(Times(bottom6, top), bottom), 250, 1, 1);
            x = Times(Times(Times(Times(x, top), bottom), bottom), bottom);
            if (!Same(Times(Times(x, x), bottom), top)) x = Times(x, SqrtM1);
            if (!Same(Times(Times(x, x), bottom), top)) return null;
            if ((PackNumber(x)[0] & 1) == bytes[31] >> 7) x = Minus(Zero, x);
            return new[] { x, y, One, Times(x, y) };
        }

        private static bool Same(long[] a, long[] b) => PackNumber(a).SequenceEqual(PackNumber(b));

        /// <summary>64 bytes modulo the order of the group.</summary>
        private static byte[] Reduce(long[] x)
        {
            for (var i = 63; i >= 32; i--)
            {
                long over = 0;
                for (var j = i - 32; j < i - 12; j++)
                {
                    x[j] += over - 16 * x[i] * L[j - (i - 32)];
                    over = (x[j] + 128) >> 8;
                    x[j] -= over << 8;
                }
                x[i - 12] += over;
                x[i] = 0;
            }
            long carry = 0;
            var last = x[31] >> 4;
            for (var j = 0; j < 32; j++)
            {
                x[j] += carry - last * L[j];
                carry = x[j] >> 8;
                x[j] &= 255;
            }
            for (var j = 0; j < 32; j++) x[j] -= carry * L[j];
            var result = new byte[32];
            for (var i = 0; i < 32; i++)
            {
                x[i + 1] += x[i] >> 8;
                result[i] = (byte)x[i];
            }
            return result;
        }
    }
}
