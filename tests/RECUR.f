C     Recursion: RECURSIVE functions with RESULT, recursive subroutines,
C     a recursive function that calls itself twice, deep recursion.
      PROGRAM RECUR
      INTEGER FACT, FIB, ACK, GCD, DEPTH, I
      DOUBLE PRECISION POW
      PRINT *, FACT(10)
      WRITE (*,'(10I4)') (FIB(I), I = 1, 10)
      PRINT *, POW(2.0D0, 10)
      PRINT *, ACK(2, 3), GCD(1071, 462)
      CALL CNT(3)
      PRINT *, DEPTH(200000)
      END
      RECURSIVE INTEGER FUNCTION FACT(N) RESULT(R)
      INTEGER N
      IF (N .LE. 1) THEN
        R = 1
      ELSE
        R = N * FACT(N-1)
      END IF
      END
      RECURSIVE FUNCTION FIB(N) RESULT(F)
      INTEGER N, F
      IF (N .LT. 3) THEN
        F = 1
      ELSE
        F = FIB(N-1) + FIB(N-2)
      END IF
      END
      RECURSIVE DOUBLE PRECISION FUNCTION POW(X, N) RESULT(P)
      DOUBLE PRECISION X
      INTEGER N
      IF (N .EQ. 0) THEN
        P = 1
      ELSE
        P = X * POW(X, N-1)
      END IF
      END
      RECURSIVE INTEGER FUNCTION ACK(M, N) RESULT(A)
      INTEGER M, N
      IF (M .EQ. 0) THEN
        A = N + 1
      ELSE IF (N .EQ. 0) THEN
        A = ACK(M-1, 1)
      ELSE
        A = ACK(M-1, ACK(M, N-1))
      END IF
      END
      RECURSIVE INTEGER FUNCTION GCD(A, B) RESULT(G)
      INTEGER A, B
      IF (B .EQ. 0) THEN
        G = A
      ELSE
        G = GCD(B, MOD(A, B))
      END IF
      END
      RECURSIVE SUBROUTINE CNT(N)
      INTEGER N, K
      K = N
      IF (N .GT. 0) THEN
        CALL CNT(N-1)
        PRINT *, K
      END IF
      END
      RECURSIVE INTEGER FUNCTION DEPTH(N) RESULT(R)
      INTEGER N
      IF (N .EQ. 0) THEN
        R = 0
      ELSE
        R = 1 + DEPTH(N-1)
      END IF
      END
