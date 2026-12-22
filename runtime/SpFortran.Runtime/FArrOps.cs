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
