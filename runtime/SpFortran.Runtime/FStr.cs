using System;
using System.Diagnostics;
using System.Text;

namespace SpFortran.Runtime
{
    /// <summary>A Fortran CHARACTER entity: a view of Len bytes at Off in a byte buffer. A CHARACTER
    /// variable owns its buffer; a substring, a dummy argument or a member of a COMMON block is a
    /// view of someone else's bytes, so assigning through it changes the original (Fortran passes
    /// everything by reference). Bytes are Latin-1: one byte per character, as on the old machines.</summary>
    [DebuggerDisplay("{DebugText,nq}")]
    public readonly struct FStr
    {
        public readonly byte[] B;
        public readonly int Off;
        public readonly int Len;

        public FStr(byte[] b, int off, int len) { B = b; Off = off; Len = len; }

        /// <summary>A new CHARACTER*len variable, blank filled.</summary>
        public static FStr New(int len)
        {
            if (len < 0) len = 0;
            var b = new byte[len];
            b.AsSpan().Fill((byte)' ');
            return new FStr(b, 0, len);
        }

        /// <summary>A character constant ('...' or nH...).</summary>
        public static FStr Lit(string s)
        {
            var b = new byte[s.Length];
            for (int i = 0; i < s.Length; i++) b[i] = (byte)s[i];
            return new FStr(b, 0, b.Length);
        }

        public Span<byte> Span => new Span<byte>(B, Off, Len);
        public ReadOnlySpan<byte> RO => new ReadOnlySpan<byte>(B, Off, Len);

        /// <summary>NAME(from:to), 1-based and inclusive, as in Fortran.</summary>
        public FStr Sub(int from, int to)
        {
            if (from < 1 || to > Len || to < from - 1)
                throw new FortranError("substring out of bounds (" + from + ":" + to + ") of a CHARACTER*" + Len);
            return new FStr(B, Off + from - 1, to - from + 1);
        }
        public FStr Sub(int from) => Sub(from, Len);

        /// <summary>Same bytes seen with another length (a CHARACTER*n dummy given a longer actual).</summary>
        public FStr WithLen(int len) => new FStr(B, Off, Math.Min(len, Len));

        /// <summary>Fortran assignment (libf2c s_copy): copy, truncate or pad with blanks.
        /// Overlapping source and target are handled like memmove.</summary>
        public void Assign(FStr src)
        {
            int n = Math.Min(Len, src.Len);
            Buffer.BlockCopy(src.B, src.Off, B, Off, n);
            if (n < Len) new Span<byte>(B, Off + n, Len - n).Fill((byte)' ');
        }

        public byte this[int i] { get => B[Off + i]; set => B[Off + i] = value; }

        public override string ToString() => Encoding.Latin1.GetString(B, Off, Len);
        string DebugText => B == null ? "(none)" : "\"" + ToString() + "\"";
    }

    /// <summary>An array of CHARACTER*ElemLen: Count elements packed end to end in one byte buffer.
    /// Index 0-based (the compiler turns Fortran subscripts into a 0-based linear index).</summary>
    [DebuggerDisplay("CHARACTER*{ElemLen} array")]
    public readonly struct FChars
    {
        public readonly byte[] B;
        public readonly int Off;
        public readonly int ElemLen;

        public FChars(byte[] b, int off, int elemLen) { B = b; Off = off; ElemLen = elemLen; }

        public static FChars New(int count, int elemLen)
        {
            var b = new byte[Math.Max(0, count * elemLen)];
            b.AsSpan().Fill((byte)' ');
            return new FChars(b, 0, elemLen);
        }

        public FStr this[int i]
        {
            get
            {
                int o = Off + i * ElemLen;
                if (i < 0 || o + ElemLen > B.Length) throw new IndexOutOfRangeException();
                return new FStr(B, o, ElemLen);
            }
        }

        /// <summary>The array from element i onwards (an element passed as an actual argument).</summary>
        public FChars At(int i) => new FChars(B, Off + i * ElemLen, ElemLen);
        /// <summary>The same storage seen with another element length (CHARACTER*n dummy array).</summary>
        public FChars WithLen(int len) => new FChars(B, Off, len);
        /// <summary>Number of whole elements from Off to the end of the storage.</summary>
        public int Count => ElemLen == 0 ? 0 : (B.Length - Off) / ElemLen;
        /// <summary>All the elements as one string (for internal files and I/O of a whole array).</summary>
        public FStr All(int count) => new FStr(B, Off, count * ElemLen);
    }
}
