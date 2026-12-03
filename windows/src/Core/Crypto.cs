using System;
using System.Security.Cryptography;

namespace Huayi.Core
{
    /// <summary>
    /// X25519（RFC 7748）标量乘法。
    ///
    /// .NET Framework 4.8 没有 Curve25519，而 WARP 注册必须先提交公钥，
    /// 所以这里自带一份实现。算法与 TweetNaCl 的 curve25519 一致：
    /// 16 个 16-bit limb，模 2^255-19，用 Car25519 做进位规约。
    /// 正确性由 --selftest 里的 RFC 7748 官方向量校验。
    /// </summary>
    public static class X25519
    {
        /// <summary>121665 = 0x1DB41，按 16-bit limb 展开。</summary>
        private static readonly long[] Curve121665 =
        {
            0xDB41, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0
        };

        public static byte[] Scalarmult(byte[] scalar, byte[] point)
        {
            if (scalar == null || scalar.Length != 32) throw new ArgumentException("scalar 必须是 32 字节");
            if (point == null || point.Length != 32) throw new ArgumentException("point 必须是 32 字节");

            var z = new byte[32];
            Array.Copy(scalar, z, 32);
            z[31] = (byte)((z[31] & 127) | 64);
            z[0] &= 248;

            var x = Unpack(point);

            var a = Zero();
            var b = Copy(x);
            var c = Zero();
            var d = Zero();
            var e = Zero();
            var f = Zero();
            c[0] = 0;
            a[0] = 1;
            d[0] = 1;

            for (int i = 254; i >= 0; i--)
            {
                int bit = (z[i >> 3] >> (i & 7)) & 1;
                Select(a, b, bit);
                Select(c, d, bit);

                Add(e, a, c);
                Sub(a, a, c);
                Add(c, b, d);
                Sub(b, b, d);

                Square(d, e);
                Square(f, a);

                Mul(a, c, a);
                Mul(c, b, e);

                Add(e, a, c);
                Sub(a, a, c);
                Square(b, a);
                Sub(c, d, f);
                Mul(a, c, Curve121665);
                Add(a, a, d);
                Mul(c, c, a);
                Mul(a, d, f);
                Mul(d, b, x);
                Square(b, e);

                Select(a, b, bit);
                Select(c, d, bit);
            }

            Invert(c, c);
            Mul(a, a, c);
            return Pack(a);
        }

        public static byte[] BasePoint()
        {
            var point = new byte[32];
            point[0] = 9;
            return point;
        }

        public static byte[] PublicFromPrivate(byte[] privateKey)
        {
            return Scalarmult(privateKey, BasePoint());
        }

        /// <summary>WireGuard 的私钥就是 32 字节随机数，夹紧在计算时发生。</summary>
        public static byte[] NewPrivateKey()
        {
            var bytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }
            return bytes;
        }

        private static long[] Zero()
        {
            return new long[16];
        }

        private static long[] Copy(long[] source)
        {
            var result = new long[16];
            Array.Copy(source, result, 16);
            return result;
        }

        private static void Carry(long[] o)
        {
            for (int i = 0; i < 16; i++)
            {
                o[i] += 1L << 16;
                long c = o[i] >> 16;
                long carry = c - 1;
                if (i < 15) o[i + 1] += carry;
                else o[0] += 38 * carry;
                o[i] -= c << 16;
            }
        }

        private static void Select(long[] p, long[] q, int bit)
        {
            long mask = ~((long)bit - 1);
            for (int i = 0; i < 16; i++)
            {
                long t = mask & (p[i] ^ q[i]);
                p[i] ^= t;
                q[i] ^= t;
            }
        }

        private static byte[] Pack(long[] n)
        {
            var t = Copy(n);
            var m = new long[16];

            Carry(t);
            Carry(t);
            Carry(t);

            for (int round = 0; round < 2; round++)
            {
                m[0] = t[0] - 0xffed;
                for (int i = 1; i < 15; i++)
                {
                    m[i] = t[i] - 0xffff - ((m[i - 1] >> 16) & 1);
                    m[i - 1] &= 0xffff;
                }
                m[15] = t[15] - 0x7fff - ((m[14] >> 16) & 1);
                int borrow = (int)((m[15] >> 16) & 1);
                m[14] &= 0xffff;
                Select(t, m, 1 - borrow);
            }

            var result = new byte[32];
            for (int i = 0; i < 16; i++)
            {
                result[2 * i] = (byte)(t[i] & 0xff);
                result[2 * i + 1] = (byte)((t[i] >> 8) & 0xff);
            }
            return result;
        }

        private static long[] Unpack(byte[] n)
        {
            var o = new long[16];
            for (int i = 0; i < 16; i++) o[i] = n[2 * i] + ((long)n[2 * i + 1] << 8);
            o[15] &= 0x7fff;
            return o;
        }

        private static void Add(long[] o, long[] a, long[] b)
        {
            for (int i = 0; i < 16; i++) o[i] = a[i] + b[i];
        }

        private static void Sub(long[] o, long[] a, long[] b)
        {
            for (int i = 0; i < 16; i++) o[i] = a[i] - b[i];
        }

        private static void Mul(long[] o, long[] a, long[] b)
        {
            var t = new long[31];
            for (int i = 0; i < 16; i++)
            {
                long ai = a[i];
                for (int j = 0; j < 16; j++) t[i + j] += ai * b[j];
            }
            for (int i = 0; i < 15; i++) t[i] += 38 * t[i + 16];
            Array.Copy(t, o, 16);
            Carry(o);
            Carry(o);
        }

        private static void Square(long[] o, long[] a)
        {
            Mul(o, a, a);
        }

        private static void Invert(long[] o, long[] input)
        {
            var c = Copy(input);
            for (int a = 253; a >= 0; a--)
            {
                Square(c, c);
                if (a != 2 && a != 4) Mul(c, c, input);
            }
            Array.Copy(c, o, 16);
        }
    }

    public static class KeyCodec
    {
        public static string Encode(byte[] key)
        {
            return Convert.ToBase64String(key);
        }

        public static byte[] Decode(string key)
        {
            return Convert.FromBase64String(key);
        }

        public static string Hex(byte[] bytes)
        {
            var sb = new System.Text.StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        public static byte[] FromHex(string hex)
        {
            var bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return bytes;
        }
    }
}
