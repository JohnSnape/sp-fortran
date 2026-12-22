C     BIT FUNCTIONS
      PROGRAM BITS
      INTEGER M, I, J, L
      PARAMETER (M = 6)
      I = IAND(12, 10)
      J = IOR(12, 10)
      L = IEOR(12, 10)
      WRITE (*,*) I, J, L, NOT(I)
      N1 = -1
      N28 = -28
      WRITE (*,*) ISHFT(1, 4), ISHFT(N1, N28), ISHFT(256, -4)
      WRITE (*,*) IBITS(255, 2, 3), IBSET(0, 5), IBCLR(15, 0)
      WRITE (*,*) BTEST(5, 0), BTEST(5, 1), IAND(M, 3)
      WRITE (*,*) ISHFT(1, 31), ISHFT(N1, -1)
      END
