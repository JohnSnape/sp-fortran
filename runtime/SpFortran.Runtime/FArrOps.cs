using System;
using System.Numerics;

namespace SpFortran.Runtime
{
    public static partial class FOps
    {
        public static void Conform(int a, int b)
        {
            if (a != b) throw new FortranError("the arrays in an expression have different sizes (" + a + " and " + b + ")");
        }

        public static T Sum<T>(FArr<T> a, int n) where T : unmanaged, INumber<T>
        {
            T s = T.Zero;
            for (int i = 0; i < n; i++) s += a[i];
            return s;
        }

        public static T Product<T>(FArr<T> a, int n) where T : unmanaged, INumber<T>
        {
            T s = T.One;
            for (int i = 0; i < n; i++) s *= a[i];
            return s;
        }

        public static T MaxVal<T>(FArr<T> a, int n) where T : unmanaged, INumber<T>, IMinMaxValue<T>
        {
            T s = T.MinValue;
            for (int i = 0; i < n; i++) if (a[i] > s) s = a[i];
            return s;
        }

        public static T MinVal<T>(FArr<T> a, int n) where T : unmanaged, INumber<T>, IMinMaxValue<T>
        {
            T s = T.MaxValue;
            for (int i = 0; i < n; i++) if (a[i] < s) s = a[i];
            return s;
        }

        /// <summary>MATMUL(A, B): A is n by k (n = -1 if A is a vector of k), B is k by m (m = -1 if B is a vector of k).
        /// The result has n*m elements (n or m taken as 1 for a vector).</summary>
        public static T[] Matmul<T>(FArr<T> a, int n, int ka, FArr<T> b, int kb, int m) where T : unmanaged, INumber<T>
        {
            if (ka != kb) throw new FortranError("MATMUL: the arrays don't fit (" + ka + " columns and " + kb + " rows)");
            int rn = n < 0 ? 1 : n, rm = m < 0 ? 1 : m;
            var r = new T[rn * rm];
            for (int j = 0; j < rm; j++)
                for (int i = 0; i < rn; i++)
                {
                    T s = T.Zero;
                    for (int p = 0; p < ka; p++) s += a[i + p * rn] * b[p + j * ka];
                    r[i + j * rn] = s;
                }
            return r;
        }

        /// <summary>TRANSPOSE of an n by m array: an m by n array.</summary>
        public static T[] Transpose<T>(FArr<T> a, int n, int m) where T : unmanaged
        {
            var r = new T[n * m];
            for (int j = 0; j < m; j++)
                for (int i = 0; i < n; i++)
                    r[j + i * m] = a[i + j * n];
            return r;
        }

        /// <summary>RESHAPE: the first c elements of a (n of them), then elements of pad (pn of them, used over again) if a has fewer than c.</summary>
        public static T[] Reshape<T>(FArr<T> a, int n, int c, FArr<T> pad, int pn) where T : unmanaged
        {
            if (n < c && pn == 0) throw new FortranError("RESHAPE: the source has " + n + " elements but the result needs " + c + " (give a PAD)");
            var r = new T[c];
            for (int i = 0; i < c; i++) r[i] = i < n ? a[i] : pad[(i - n) % pn];
            return r;
        }

        /// <summary>SPREAD: ncopies copies of a (of extents ext; none for a single value) along a new dimension dim (counted from 1).</summary>
        public static T[] Spread<T>(FArr<T> a, int[] ext, int dim, int ncopies) where T : unmanaged
        {
            int inner = 1, total = 1;
            for (int i = 0; i < ext.Length; i++) { if (i < dim - 1) inner *= ext[i]; total *= ext[i]; }
            var r = new T[total * ncopies];
            if (total == 0 || ncopies == 0) return r;
            int outer = total / inner;
            for (int o = 0; o < outer; o++)
                for (int c = 0; c < ncopies; c++)
                    for (int i = 0; i < inner; i++)
                        r[i + inner * (c + ncopies * o)] = a[i + inner * o];
            return r;
        }

        /// <summary>CSHIFT: a (of extents ext) with each row along dimension dim (from 1) moved round by shift places:
        /// element j of the result is element j + shift of a, counting round the end.</summary>
        public static T[] Cshift<T>(FArr<T> a, int[] ext, int dim, int shift) where T : unmanaged
        {
            int inner = 1, total = 1;
            for (int i = 0; i < ext.Length; i++) { if (i < dim - 1) inner *= ext[i]; total *= ext[i]; }
            var r = new T[total];
            int len = ext[dim - 1];
            if (total == 0) return r;
            int outer = total / (inner * len);
            int sh = (int)(((long)shift % len + len) % len);
            for (int o = 0; o < outer; o++)
                for (int j = 0; j < len; j++)
                {
                    int src = j + sh; if (src >= len) src -= len;
                    for (int i = 0; i < inner; i++)
                        r[i + inner * (j + len * o)] = a[i + inner * (src + len * o)];
                }
            return r;
        }

        /// <summary>EOSHIFT: like CSHIFT but the elements shifted off one end are lost and the places left at the other end get boundary.</summary>
        public static T[] Eoshift<T>(FArr<T> a, int[] ext, int dim, int shift, T boundary) where T : unmanaged
        {
            int inner = 1, total = 1;
            for (int i = 0; i < ext.Length; i++) { if (i < dim - 1) inner *= ext[i]; total *= ext[i]; }
            var r = new T[total];
            int len = ext[dim - 1];
            if (total == 0) return r;
            int outer = total / (inner * len);
            for (int o = 0; o < outer; o++)
                for (int j = 0; j < len; j++)
                {
                    long src = (long)j + shift;
                    bool inside = src >= 0 && src < len;
                    for (int i = 0; i < inner; i++)
                        r[i + inner * (j + len * o)] = inside ? a[i + inner * ((int)src + len * o)] : boundary;
                }
            return r;
        }

        /// <summary>PACK: the elements of a (n of them) where mask (mn of them) is true, one after the other;
        /// with a vector (vn elements, or -1 for none) the result is as long as the vector and ends with its elements.</summary>
        public static T[] Pack<T>(FArr<T> a, int n, FArr<bool> mask, int mn, FArr<T> vec, int vn) where T : unmanaged
        {
            Conform(n, mn);
            int cnt = 0;
            for (int i = 0; i < n; i++) if (mask[i]) cnt++;
            if (vn >= 0 && vn < cnt) throw new FortranError("PACK: the VECTOR has " + vn + " elements but the MASK selects " + cnt);
            var r = new T[vn >= 0 ? vn : cnt];
            for (int i = cnt; i < r.Length; i++) r[i] = vec[i];
            int k = 0;
            for (int i = 0; i < n; i++) if (mask[i]) r[k++] = a[i];
            return r;
        }

        /// <summary>UNPACK: an array shaped like mask (mn elements): its true places take the elements of vec (vn of them) in turn, the others
        /// the elements of field (fn of them, or one value for all when fn is -1).</summary>
        public static T[] Unpack<T>(FArr<T> vec, int vn, FArr<bool> mask, int mn, FArr<T> field, int fn) where T : unmanaged
        {
            if (fn >= 0) Conform(mn, fn);
            var r = new T[mn];
            int k = 0;
            for (int i = 0; i < mn; i++)
            {
                if (mask[i])
                {
                    if (k >= vn) throw new FortranError("UNPACK: the MASK selects more elements than the VECTOR has (" + vn + ")");
                    r[i] = vec[k++];
                }
                else r[i] = fn < 0 ? field[0] : field[i];
            }
            return r;
        }

        public static T Dot<T>(FArr<T> a, FArr<T> b, int n) where T : unmanaged, INumber<T>
        {
            T s = T.Zero;
            for (int i = 0; i < n; i++) s += a[i] * b[i];
            return s;
        }

        public static int Count(FArr<bool> a, int n)
        {
            int c = 0;
            for (int i = 0; i < n; i++) if (a[i]) c++;
            return c;
        }

        public static bool Any(FArr<bool> a, int n)
        {
            for (int i = 0; i < n; i++) if (a[i]) return true;
            return false;
        }

        public static bool All(FArr<bool> a, int n)
        {
            for (int i = 0; i < n; i++) if (!a[i]) return false;
            return true;
        }
    }
}
