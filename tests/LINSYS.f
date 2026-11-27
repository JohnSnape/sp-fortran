C     LINSYS.F - A NUMERICAL PROGRAM IN THE OLD STYLE: GAUSSIAN
C     ELIMINATION WITH PARTIAL PIVOTING ON A MATRIX PASSED WITH ITS
C     LEADING DIMENSION, COLUMN OPERATIONS DONE BY PASSING A(K,J) AS
C     THE START OF A VECTOR, PLUS SIMPSON'S RULE AND A PRIME SIEVE.
      PROGRAM LINSYS
      INTEGER LDA, N
      PARAMETER (LDA = 10, N = 6)
      DOUBLE PRECISION A(LDA, N), B(N), X(N), R(N), HILB
      INTEGER IPVT(N), INFO, I, J
      REAL SIMP, F
      EXTERNAL F
      LOGICAL PRIME(200)
      INTEGER NP
C
C     A HILBERT-LIKE MATRIX WITH A KNOWN SOLUTION X(I) = I
      DO 20 J = 1, N
         DO 10 I = 1, N
            A(I,J) = HILB(I, J)
   10    CONTINUE
   20 CONTINUE
      DO 40 I = 1, N
         B(I) = 0.0D0
         DO 30 J = 1, N
            B(I) = B(I) + A(I,J) * DBLE(J)
   30    CONTINUE
         R(I) = B(I)
   40 CONTINUE
      CALL GEFA(A, LDA, N, IPVT, INFO)
      WRITE (6, 100) INFO, (IPVT(I), I = 1, N)
      CALL GESL(A, LDA, N, IPVT, B)
      DO 50 I = 1, N
         X(I) = B(I)
         WRITE (6, 101) I, X(I), X(I) - DBLE(I)
   50 CONTINUE
C
      WRITE (6, 102) SIMP(0.0, 3.14159265, 100)
      CALL SIEVE(PRIME, 200, NP)
      WRITE (6, 103) NP
      WRITE (6, 104) (PRIME(I), I = 1, 40)
  100 FORMAT (1X, 'INFO', I3, ' PIVOTS', 10I3)
  101 FORMAT (1X, I3, F22.15, E12.3)
  102 FORMAT (1X, 'INTEGRAL OF SIN 0..PI =', F12.8)
  103 FORMAT (1X, I4, ' PRIMES BELOW 200')
  104 FORMAT (1X, 40L2)
      END
C
      DOUBLE PRECISION FUNCTION HILB(I, J)
      INTEGER I, J
      HILB = 1.0D0 / DBLE(I + J - 1)
      IF (I .EQ. J) HILB = HILB + 1.0D0
      END
C
      SUBROUTINE GEFA(A, LDA, N, IPVT, INFO)
      INTEGER LDA, N, IPVT(*), INFO
      DOUBLE PRECISION A(LDA, *)
      DOUBLE PRECISION T
      INTEGER IAMAX, J, K, KP1, L, NM1
      INFO = 0
      NM1 = N - 1
      IF (NM1 .LT. 1) GO TO 70
      DO 60 K = 1, NM1
         KP1 = K + 1
         L = IAMAX(N - K + 1, A(K,K), 1) + K - 1
         IPVT(K) = L
         IF (A(L,K) .EQ. 0.0D0) GO TO 40
            IF (L .EQ. K) GO TO 10
               T = A(L,K)
               A(L,K) = A(K,K)
               A(K,K) = T
   10       CONTINUE
            T = -1.0D0 / A(K,K)
            CALL SCAL(N - K, T, A(K+1,K), 1)
            DO 30 J = KP1, N
               T = A(L,J)
               IF (L .EQ. K) GO TO 20
                  A(L,J) = A(K,J)
                  A(K,J) = T
   20          CONTINUE
               CALL AXPY(N - K, T, A(K+1,K), 1, A(K+1,J), 1)
   30       CONTINUE
         GO TO 50
   40    CONTINUE
            INFO = K
   50    CONTINUE
   60 CONTINUE
   70 CONTINUE
      IPVT(N) = N
      IF (A(N,N) .EQ. 0.0D0) INFO = N
      END
C
      SUBROUTINE GESL(A, LDA, N, IPVT, B)
      INTEGER LDA, N, IPVT(*)
      DOUBLE PRECISION A(LDA, *), B(*)
      DOUBLE PRECISION T
      INTEGER K, KB, L, NM1
      NM1 = N - 1
      DO 20 K = 1, NM1
         L = IPVT(K)
         T = B(L)
         IF (L .EQ. K) GO TO 10
            B(L) = B(K)
            B(K) = T
   10    CONTINUE
         CALL AXPY(N - K, T, A(K+1,K), 1, B(K+1), 1)
   20 CONTINUE
      DO 40 KB = 1, N
         K = N + 1 - KB
         B(K) = B(K) / A(K,K)
         T = -B(K)
         CALL AXPY(K - 1, T, A(1,K), 1, B(1), 1)
   40 CONTINUE
      END
C
      INTEGER FUNCTION IAMAX(N, DX, INCX)
      INTEGER N, INCX, I, IX
      DOUBLE PRECISION DX(*), DMAX
      IAMAX = 1
      DMAX = DABS(DX(1))
      IX = 1 + INCX
      DO 10 I = 2, N
         IF (DABS(DX(IX)) .LE. DMAX) GO TO 5
         IAMAX = I
         DMAX = DABS(DX(IX))
    5    IX = IX + INCX
   10 CONTINUE
      END
C
      SUBROUTINE SCAL(N, DA, DX, INCX)
      INTEGER N, INCX, I
      DOUBLE PRECISION DA, DX(*)
      DO 10 I = 1, N*INCX, INCX
         DX(I) = DA * DX(I)
   10 CONTINUE
      END
C
      SUBROUTINE AXPY(N, DA, DX, INCX, DY, INCY)
      INTEGER N, INCX, INCY, I
      DOUBLE PRECISION DA, DX(*), DY(*)
      IF (N .LE. 0) RETURN
      IF (DA .EQ. 0.0D0) RETURN
      DO 10 I = 1, N
         DY(I) = DY(I) + DA * DX(I)
   10 CONTINUE
      END
C
      REAL FUNCTION F(X)
      REAL X
      F = SIN(X)
      END
C
      REAL FUNCTION SIMP(A, B, N)
      REAL A, B, H, S, F
      INTEGER N, I
      H = (B - A) / REAL(N)
      S = F(A) + F(B)
      DO 10 I = 1, N - 1, 2
         S = S + 4.0 * F(A + REAL(I) * H)
   10 CONTINUE
      DO 20 I = 2, N - 2, 2
         S = S + 2.0 * F(A + REAL(I) * H)
   20 CONTINUE
      SIMP = S * H / 3.0
      END
C
      SUBROUTINE SIEVE(P, N, COUNT)
      INTEGER N, COUNT, I, J
      LOGICAL P(N)
      DO 10 I = 1, N
         P(I) = .TRUE.
   10 CONTINUE
      P(1) = .FALSE.
      DO 30 I = 2, N
         IF (.NOT. P(I)) GO TO 30
         DO 20 J = I*I, N, I
            P(J) = .FALSE.
   20    CONTINUE
   30 CONTINUE
      COUNT = 0
      DO 40 I = 1, N
         IF (P(I)) COUNT = COUNT + 1
   40 CONTINUE
      END
