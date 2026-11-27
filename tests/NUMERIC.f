C     NUMERIC.F - ARITHMETIC RULES AND INTRINSIC FUNCTIONS
      PROGRAM NUMER
      INTEGER I, J, K
      REAL X, Y, Z
      DOUBLE PRECISION D, E
      COMPLEX C, W
C     INTEGER DIVISION, MOD, SIGN, DIM
      WRITE (6, 100) 7/2, -7/2, 7/(-2), MOD(7,3), MOD(-7,3), MOD(7,-3)
      WRITE (6, 100) ISIGN(5,-1), ISIGN(-5,2), IDIM(7,3), IDIM(3,7),
     &   MAX(3,9,4), MIN(3,9,-4)
      J = -1
      K = -3
      WRITE (6, 100) 2**10, (-2)**3, 2**J, 1**K, (-1)**K, 3**0, 5**J
C     MIXED MODE
      I = 7
      X = 2.0
      WRITE (6, 101) I/2*X, I*X/2, X**I, X**0.5, I/X, 1/3*X, X/3*3
      D = 1.0D0 / 3.0D0
      X = 1.0 / 3.0
      WRITE (6, 102) D, X, D + X, DBLE(X), SNGL(D)
C     REAL INTRINSICS
      X = 2.75
      Y = -2.75
      WRITE (6, 101) ABS(Y), AINT(X), AINT(Y), ANINT(X), ANINT(Y),
     &   AMOD(X, 1.0), AMOD(Y, 1.0)
      WRITE (6, 100) INT(X), INT(Y), NINT(X), NINT(Y), NINT(2.5),
     &   NINT(-2.5)
      WRITE (6, 101) SIGN(X, -1.0), DIM(X, 1.0), DIM(1.0, X),
     &   AMAX1(X, Y, 0.0), AMIN1(X, Y), FLOAT(I), REAL(I)
      WRITE (6, 103) SQRT(X), EXP(X), ALOG(X), ALOG10(X), SIN(X),
     &   COS(X), TAN(X)
      WRITE (6, 103) ATAN(X), ATAN2(Y, X), ASIN(0.5), ACOS(0.5),
     &   SINH(1.0), COSH(1.0), TANH(1.0)
C     DOUBLE PRECISION INTRINSICS
      D = 2.75D0
      WRITE (6, 104) DSQRT(D), DEXP(D), DLOG(D), DSIN(D), DCOS(D),
     &   DATAN(D)
      WRITE (6, 104) D**2, D**3, D**7, D**(-2), D**1.5D0,
     &   DPROD(1.5, 2.5)
      E = 0.0D0
      DO 10 K = 1, 10
         E = E + 0.1D0
   10 CONTINUE
      WRITE (6, 104) E, E - 1.0D0
C     SINGLE PRECISION ACCUMULATION (ROUNDING MUST MATCH)
      Z = 0.0
      DO 20 K = 1, 1000
         Z = Z + 0.001
   20 CONTINUE
      WRITE (6, 105) Z, Z*Z, Z**3, Z**4, Z**5
      Z = 1.1
      DO 21 K = 1, 30
         Z = Z * 1.1 - 0.05
   21 CONTINUE
      WRITE (6, 105) Z
C     COMPLEX
      C = (1.0, 2.0)
      W = CMPLX(3.0, -1.0)
      WRITE (6, 106) C + W, C - W, C * W, C / W
      WRITE (6, 106) C**2, C**3, CONJG(C), CMPLX(ABS(C), AIMAG(C))
      WRITE (6, 106) CSQRT(C), CEXP(C), CLOG(C), CSIN(C)
      WRITE (6, 106) C * 2.0, REAL(C) + AIMAG(W), C + 1
      WRITE (6, *) C, W, C * W
C     LOGICAL OPERATORS
      WRITE (6, 107) .TRUE. .AND. .FALSE., .TRUE. .OR. .FALSE.,
     &   .NOT. .TRUE., .TRUE. .EQV. .FALSE., .TRUE. .NEQV. .FALSE.,
     &   3 .GT. 2 .AND. 2 .GE. 2
C     INTEGER OVERFLOW WRAPS (AS IN C)
      I = 2147483647
      J = I + 1
      WRITE (6, 100) J, I*2
C     CHARACTER INTRINSICS
      WRITE (6, 100) ICHAR('A'), ICHAR(' '), LEN('HELLO'),
     &   INDEX('ABCABC', 'CA'), INDEX('ABC', 'X')
      WRITE (6, 108) CHAR(72), CHAR(73), LGE('B', 'A'), LLT('B', 'A'),
     &   'ABC' .LT. 'ABD', 'AB' .EQ. 'AB  '
  100 FORMAT (1X, 7I11)
  101 FORMAT (1X, 7F10.4)
  102 FORMAT (1X, F20.17, F12.9, F20.17, F20.17, F12.9)
  103 FORMAT (1X, 7E15.7)
  104 FORMAT (1X, 6D22.15)
  105 FORMAT (1X, 5E16.8)
  106 FORMAT (1X, 4('(', F9.5, ',', F9.5, ')'))
  107 FORMAT (1X, 6L3)
  108 FORMAT (1X, 2A1, 4L3)
      END
