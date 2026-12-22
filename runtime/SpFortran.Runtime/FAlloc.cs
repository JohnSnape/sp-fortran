using System;

namespace SpFortran.Runtime
{
    /// <summary>An ALLOCATABLE array: the storage and its bounds, which are only known after ALLOCATE.
    /// It is a class so a procedure that receives it can allocate or free the caller's array.</summary>
    public sealed class FAlloc<T> where T : unmanaged
    {
        public T[] A;
        public readonly int Rank;
        public readonly int[] Lo, Ext;

        public FAlloc(int rank) { Rank = rank; Lo = new int[rank]; Ext = new int[rank]; }

        public bool IsAlloc => A != null;
        public int Size => A == null ? 0 : A.Length;

        T[] Need() => A ?? throw new FortranError("an array that isn't allocated was used");

        public ref T this[int i] => ref Need()[i];
        public FArr<T> At(int i) => new FArr<T>(Need(), i);
        public static implicit operator FArr<T>(FAlloc<T> a) => new FArr<T>(a.Need(), 0);

        /// <summary>b holds lower and upper bound of each dimension. 0 is success, 1 already allocated, 2 out of memory.</summary>
        public int TryAllocate(params int[] b)
        {
            if (A != null) return 1;
            long n = 1;
            var lo = new int[Rank]; var ext = new int[Rank];
            for (int i = 0; i < Rank; i++)
            {
                long e = Math.Max(0L, (long)b[2 * i + 1] - b[2 * i] + 1);
                lo[i] = b[2 * i]; ext[i] = (int)e;
                n *= e;
                if (n > int.MaxValue / 8) return 2;
            }
            try { A = new T[n]; } catch (OutOfMemoryException) { return 2; }
            Array.Copy(lo, Lo, Rank); Array.Copy(ext, Ext, Rank);
            return 0;
        }

        public void Allocate(params int[] b)
        {
            int r = TryAllocate(b);
            if (r == 1) throw new FortranError("ALLOCATE of an array that is already allocated");
            if (r != 0) throw new FortranError("ALLOCATE ran out of memory");
        }

        public int TryDeallocate() { if (A == null) return 1; A = null; return 0; }
        public void Deallocate() { if (TryDeallocate() != 0) throw new FortranError("DEALLOCATE of an array that isn't allocated"); }
    }
}
