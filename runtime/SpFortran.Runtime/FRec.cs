using System;

namespace SpFortran.Runtime
{
    /// <summary>A derived-type value (or an array of them): bytes laid out component after component,
    /// like a COMMON block. A copy of the struct is another view of the same bytes, so passing one to a
    /// procedure shares it, as Fortran does.</summary>
    public readonly struct FRec
    {
        public readonly byte[] B;
        public readonly int Off;
        public FRec(byte[] b, int off) { B = b; Off = off; }
        public static FRec New(int size) => new FRec(new byte[Math.Max(size, 1)], 0);

        public ref T At<T>(int off) where T : unmanaged => ref Storage.At<T>(B, Off + off);
        public FRec Sub(int off) => new FRec(B, Off + off);
        public FStr Str(int off, int len) => new FStr(B, Off + off, len);
        public FChars Chars(int off, int len) => new FChars(B, Off + off, len);
        public FArr<T> Arr<T>(int off, int size) where T : unmanaged => new FArr<T>(B, Off + off, size);

        public void CopyFrom(FRec src, int size) => Buffer.BlockCopy(src.B, src.Off, B, Off, size);

        // building a value, for a structure constructor: FRec.New(n).Put<float>(0, x).Put<float>(4, y)
        public FRec Put<T>(int off, T v) where T : unmanaged { At<T>(off) = v; return this; }
        public FRec PutStr(int off, int len, FStr v) { Str(off, len).Assign(v); return this; }
        public FRec PutRec(int off, int size, FRec v) { Buffer.BlockCopy(v.B, v.Off, B, Off + off, size); return this; }
    }
}
