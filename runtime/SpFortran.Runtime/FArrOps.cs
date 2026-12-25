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

        // ---- reductions with MASK= and DIM=, MAXLOC, MINLOC, and RESHAPE with ORDER=

        public static T SumM<T>(FArr<T> a, FArr<bool> m, int n) where T : unmanaged, INumber<T>
        {
            T s = T.Zero;
            for (int i = 0; i < n; i++) if (m[i]) s += a[i];
            return s;
        }

        public static T ProductM<T>(FArr<T> a, FArr<bool> m, int n) where T : unmanaged, INumber<T>
        {
            T s = T.One;
            for (int i = 0; i < n; i++) if (m[i]) s *= a[i];
            return s;
        }

        public static T MaxValM<T>(FArr<T> a, FArr<bool> m, int n) where T : unmanaged, INumber<T>, IMinMaxValue<T>
        {
            T s = T.MinValue;
            for (int i = 0; i < n; i++) if (m[i] && a[i] > s) s = a[i];
            return s;
        }

        public static T MinValM<T>(FArr<T> a, FArr<bool> m, int n) where T : unmanaged, INumber<T>, IMinMaxValue<T>
        {
            T s = T.MaxValue;
            for (int i = 0; i < n; i++) if (m[i] && a[i] < s) s = a[i];
            return s;
        }

        static void DimSizes(int[] ext, int dim, out int inner, out int len, out int outer)
        {
            inner = 1; outer = 1; len = ext[dim - 1];
            for (int i = 0; i < ext.Length; i++) { if (i < dim - 1) inner *= ext[i]; else if (i > dim - 1) outer *= ext[i]; }
        }

        /// <summary>SUM (op 0), PRODUCT (1), MAXVAL (2) or MINVAL (3) along dimension dim of an array of extents ext (mn is -1 when there is no mask).</summary>
        public static T[] ReduceDim<T>(FArr<T> a, int[] ext, int dim, int op, FArr<bool> mask, int mn) where T : unmanaged, INumber<T>, IMinMaxValue<T>
        {
            DimSizes(ext, dim, out int inner, out int len, out int outer);
            if (mn >= 0) Conform(inner * len * outer, mn);
            var r = new T[inner * outer];
            for (int o = 0; o < outer; o++)
                for (int i = 0; i < inner; i++)
                {
                    T s = op == 0 ? T.Zero : op == 1 ? T.One : op == 2 ? T.MinValue : T.MaxValue;
                    for (int j = 0; j < len; j++)
                    {
                        int k = i + inner * (j + len * o);
                        if (mn >= 0 && !mask[k]) continue;
                        T v = a[k];
                        if (op == 0) s += v; else if (op == 1) s *= v; else if (op == 2) { if (v > s) s = v; } else if (v < s) s = v;
                    }
                    r[i + inner * o] = s;
                }
            return r;
        }

        public static int[] CountDim(FArr<bool> a, int[] ext, int dim)
        {
            DimSizes(ext, dim, out int inner, out int len, out int outer);
            var r = new int[inner * outer];
            for (int o = 0; o < outer; o++)
                for (int i = 0; i < inner; i++)
                    for (int j = 0; j < len; j++) if (a[i + inner * (j + len * o)]) r[i + inner * o]++;
            return r;
        }

        public static bool[] AnyAllDim(FArr<bool> a, int[] ext, int dim, bool all)
        {
            DimSizes(ext, dim, out int inner, out int len, out int outer);
            var r = new bool[inner * outer];
            for (int o = 0; o < outer; o++)
                for (int i = 0; i < inner; i++)
                {
                    bool v = all;
                    for (int j = 0; j < len; j++)
                    {
                        bool x = a[i + inner * (j + len * o)];
                        if (all) { if (!x) { v = false; break; } } else if (x) { v = true; break; }
                    }
                    r[i + inner * o] = v;
                }
            return r;
        }

        /// <summary>MAXLOC or MINLOC: the subscripts (from 1) of the first largest or smallest element where the mask is true (mn is -1 for no mask); all 0 if there is none.</summary>
        public static int[] Loc<T>(FArr<T> a, int[] ext, FArr<bool> mask, int mn, bool max) where T : unmanaged, INumber<T>
        {
            int n = 1;
            foreach (int e in ext) n *= e;
            if (mn >= 0) Conform(n, mn);
            int best = -1;
            for (int i = 0; i < n; i++)
            {
                if (mn >= 0 && !mask[i]) continue;
                if (best < 0 || (max ? a[i] > a[best] : a[i] < a[best])) best = i;
            }
            var r = new int[ext.Length];
            if (best >= 0)
                for (int d = 0; d < ext.Length; d++) { r[d] = best % ext[d] + 1; best /= ext[d]; }
            return r;
        }

        /// <summary>The elements of src (taken in the order RESHAPE's ORDER= gives: order[0] is the dimension that changes fastest) put in their places in an array of extents shape.</summary>
        public static T[] Permute<T>(T[] src, int[] shape, int[] order) where T : unmanaged
        {
            int rank = shape.Length;
            var stride = new int[rank];
            int st = 1;
            for (int d = 0; d < rank; d++) { stride[d] = st; st *= shape[d]; }
            var r = new T[src.Length];
            var sub = new int[rank];
            for (int k = 0; k < src.Length; k++)
            {
                int idx = 0;
                for (int d = 0; d < rank; d++) idx += sub[d] * stride[d];
                r[idx] = src[k];
                for (int j = 0; j < rank; j++)
                {
                    int d = order[j] - 1;
                    if (++sub[d] < shape[d]) break;
                    sub[d] = 0;
                }
            }
            return r;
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
