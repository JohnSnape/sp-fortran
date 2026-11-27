using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace SpFortran.Runtime
{
    /// <summary>A Fortran array seen from a subprogram: either part of an ordinary typed .NET array
    /// (A, starting at element Off) or a stretch of a byte storage block (Raw, starting at byte Off)
    /// for arrays that live in COMMON or are EQUIVALENCEd. Indexing is 0-based and linear; the
    /// compiler works out column-major subscripts. Passing A(5) to a subroutine passes the view
    /// starting at element 5 (Fortran's sequence association).</summary>
    [DebuggerDisplay("{DebugText,nq}")]
    [DebuggerTypeProxy(typeof(FArrDebugView<>))]
    public readonly struct FArr<T> where T : unmanaged
    {
        public readonly T[] A;
        public readonly byte[] Raw;
        public readonly int Off;
        /// <summary>Bytes from one element to the next in Raw (LOGICAL takes 4 bytes in COMMON
        /// but a .NET bool is 1).</summary>
        public readonly int Stride;

        public FArr(T[] a, int off = 0) { A = a; Raw = null; Off = off; Stride = 0; }
        public FArr(byte[] raw, int byteOff) { A = null; Raw = raw; Off = byteOff; Stride = Unsafe.SizeOf<T>(); }
        public FArr(byte[] raw, int byteOff, int stride) { A = null; Raw = raw; Off = byteOff; Stride = stride; }

        public static implicit operator FArr<T>(T[] a) => new FArr<T>(a, 0);

        public ref T this[int i]
        {
            get
            {
                if (A != null) return ref A[Off + i];
                int o = Off + i * Stride;
                if (i < 0 || (uint)o > (uint)(Raw.Length - Unsafe.SizeOf<T>()))
                    throw new IndexOutOfRangeException();
                return ref Unsafe.As<byte, T>(ref Raw[o]);
            }
        }

        /// <summary>The array from element i onwards.</summary>
        public FArr<T> At(int i) => A != null ? new FArr<T>(A, Off + i) : new FArr<T>(Raw, Off + i * Stride, Stride);

        /// <summary>The same bytes seen as another type, from element i on (an array passed to a
        /// dummy argument of another type). Only arrays that live in bytes can be seen this way.</summary>
        public FArr<U> As<U>(int i) where U : unmanaged
        {
            if (typeof(U) == typeof(T)) { var same = At(i); return Unsafe.As<FArr<T>, FArr<U>>(ref same); }
            if (Raw == null) throw new FortranError("an array passed on as an array of another type must be a local, SAVEd or COMMON array");
            return new FArr<U>(Raw, Off + i * Stride, Unsafe.SizeOf<U>() == 1 && typeof(U) == typeof(bool) ? 4 : Unsafe.SizeOf<U>());
        }

        /// <summary>Elements from Off to the end of the storage.</summary>
        public int Count => A != null ? A.Length - Off : Raw == null ? 0 : (Raw.Length - Off + Stride - Unsafe.SizeOf<T>()) / Stride;

        string DebugText => A == null && Raw == null ? "(none)" : typeof(T).Name + "[" + Count + "]";
    }

    sealed class FArrDebugView<T> where T : unmanaged
    {
        readonly FArr<T> a;
        public FArrDebugView(FArr<T> a) { this.a = a; }
        [DebuggerBrowsable(DebuggerBrowsableState.RootHidden)]
        public T[] Items
        {
            get
            {
                int n = Math.Min(a.Count, 10000);
                var r = new T[n];
                for (int i = 0; i < n; i++) r[i] = a[i];
                return r;
            }
        }
    }

    /// <summary>A Fortran storage block: a COMMON block or an EQUIVALENCE group. Members are typed
    /// views at fixed byte offsets, as the old compilers laid them out (no padding).</summary>
    public static class Storage
    {
        public static ref T At<T>(byte[] b, int off) where T : unmanaged
        {
            if (off < 0 || off > b.Length - Unsafe.SizeOf<T>()) throw new IndexOutOfRangeException();
            return ref Unsafe.As<byte, T>(ref b[off]);
        }

        /// <summary>A named COMMON block, shared by every subprogram that declares it. The block is
        /// as long as the longest declaration of it seen by the compiler.</summary>
        public static byte[] Block(int size) => new byte[size];
    }

    /// <summary>A temporary that can be passed by reference: Fortran passes expressions and
    /// constants by address too, so CALL S(1.0) needs somewhere to put the 1.0.</summary>
    public sealed class Box<T> { public T V; public Box(T v) { V = v; } }
}
