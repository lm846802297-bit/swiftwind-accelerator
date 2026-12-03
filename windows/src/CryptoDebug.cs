using System;
using System.Numerics;
using Huayi.Core;

namespace Huayi
{
    /// <summary>用 BigInteger 对拍 X25519 的有限域运算。</summary>
    public static class CryptoDebug
    {
        private static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;

        public static int Main(string[] args)
        {
            int failures = 0;

            // 1) 基础域运算：x=9，算 x^2 / x^3 / x^4
            var x = Unpack(BaseNine());
            var square = Pack(Mul(x, x));
            failures += Expect("9*9", ToBig(square), 81);

            var cube = Pack(Mul(Mul(x, x), x));
            failures += Expect("9^3", ToBig(cube), 729);

            var fourth = Pack(Mul(Mul(x, x), Mul(x, x)));
            failures += Expect("9^4", ToBig(fourth), 6561);

            var inv = Pack(Invert(Copy(x)));
            var product = ToBig(Pack(Mul(Unpack(inv), x))) % P;
            failures += Expect("9*9^-1", product, 1);

            // 2) 说明：Montgomery 梯子算的是曲线上的 k*P，x(2P) 不等于 x(P)^2，
            //    因此这里不再用 9^k 做期望值；标量乘法的正确性由 SelfTest 的
            //    RFC 7748 官方向量（公钥推导 + DH）保证。

            Console.WriteLine(failures == 0 ? "CRYPTODEBUG PASS" : "CRYPTODEBUG FAIL");
            return failures;
        }

        private static byte[] BaseNine()
        {
            var b = new byte[32];
            b[0] = 9;
            return b;
        }

        private static long[] Unpack(byte[] n)
        {
            var o = new long[16];
            for (int i = 0; i < 16; i++) o[i] = n[2 * i] + ((long)n[2 * i + 1] << 8);
            o[15] &= 0x7fff;
            return o;
        }

        private static long[] Copy(long[] a)
        {
            var r = new long[16];
            Array.Copy(a, r, 16);
            return r;
        }

        private static long[] Mul(long[] a, long[] b)
        {
            var t = new long[31];
            for (int i = 0; i < 16; i++)
                for (int j = 0; j < 16; j++)
                    t[i + j] += a[i] * b[j];
            for (int i = 0; i < 15; i++) t[i] += 38 * t[i + 16];
            var o = new long[16];
            Array.Copy(t, o, 16);
            Carry(o);
            Carry(o);
            return o;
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

        private static long[] Invert(long[] input)
        {
            var c = Copy(input);
            for (int a = 253; a >= 0; a--)
            {
                c = Mul(c, c);
                if (a != 2 && a != 4) c = Mul(c, input);
            }
            return c;
        }

        private static byte[] Pack(long[] n)
        {
            var t = Copy(n);
            var m = new long[16];
            Carry(t); Carry(t); Carry(t);
            for (int round = 0; round < 2; round++)
            {
                m[0] = t[0] - 0xffed;
                for (int i = 1; i < 15; i++)
                {
                    m[i] = t[i] - 0xffff - ((m[i - 1] >> 16) & 1);
                    m[i - 1] &= 0xffff;
                }
                m[15] = t[15] - 0x7fff - ((m[14] >> 16) & 1);
                long borrow = (m[15] >> 16) & 1;
                m[14] &= 0xffff;
                Select(t, m, (int)(1 - borrow));
            }
            var result = new byte[32];
            for (int i = 0; i < 16; i++)
            {
                result[2 * i] = (byte)(t[i] & 0xff);
                result[2 * i + 1] = (byte)((t[i] >> 8) & 0xff);
            }
            return result;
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

        /// <summary>只做 ladder 部分，不带夹紧，用于 k=8 验证。</summary>
        private static byte[] ScalarMultBody(byte[] scalar, byte[] point)
        {
            var x = Unpack(point);
            var a = new long[16];
            var b = Copy(x);
            var c = new long[16];
            var d = new long[16];
            var e = new long[16];
            var f = new long[16];
            a[0] = 1;
            d[0] = 1;

            for (int i = 254; i >= 0; i--)
            {
                int bit = (scalar[i >> 3] >> (i & 7)) & 1;
                Select(a, b, bit);
                Select(c, d, bit);
                e = Add(a, c);
                a = Sub(a, c);
                c = Add(b, d);
                b = Sub(b, d);
                d = Mul(e, e);
                f = Mul(a, a);
                a = Mul(c, a);
                c = Mul(b, e);
                e = Add(a, c);
                a = Sub(a, c);
                b = Mul(a, a);
                c = Sub(d, f);
                var k121665 = new long[16];
                k121665[0] = 0xDB41;
                k121665[1] = 1;
                a = Mul(c, k121665);
                a = Add(a, d);
                c = Mul(c, a);
                a = Mul(d, f);
                d = Mul(b, x);
                b = Mul(e, e);
                Select(a, b, bit);
                Select(c, d, bit);
            }
            c = Invert(c);
            a = Mul(a, c);
            return Pack(a);
        }

        private static long[] Add(long[] a, long[] b)
        {
            var o = new long[16];
            for (int i = 0; i < 16; i++) o[i] = a[i] + b[i];
            return o;
        }

        private static long[] Sub(long[] a, long[] b)
        {
            var o = new long[16];
            for (int i = 0; i < 16; i++) o[i] = a[i] - b[i];
            return o;
        }

        private static BigInteger ToBig(byte[] little)
        {
            // System.Numerics.BigInteger 的 byte[] 构造函数本身就是小端
            var big = new byte[33];
            Array.Copy(little, big, 32);
            big[32] = 0;
            return new BigInteger(big);
        }

        private static int Expect(string name, BigInteger actual, BigInteger expected)
        {
            bool ok = actual == expected;
            Console.WriteLine((ok ? "  [PASS] " : "  [FAIL] ") + name + " actual=" + actual + " expected=" + expected);
            return ok ? 0 : 1;
        }
    }
}
