C     PROCS.F - PROCEDURE ARGUMENTS, ALTERNATE RETURNS, SCALARS AND
C     OTHER-TYPE ARRAYS PASSED TO ARRAY DUMMIES, CHARACTER*(*) FUNCTION
      PROGRAM PROCS
      EXTERNAL SQUARE, CUBE, SHOWIT, TWICE
      INTRINSIC SIN, ABS
      REAL SQUARE, CUBE, QUAD, TOTAL, X, W(4)
      INTEGER I, N, IW(4), K
      CHARACTER*12 PAD
      CHARACTER*12 S
      COMMON /CB/ CX
      REAL CX
C
C     FUNCTIONS PASSED TO AN INTEGRATOR, DIRECTLY AND ONE LEVEL DOWN
      WRITE (6, 100) 'SQUARE', QUAD(SQUARE, 0.0, 1.0, 50)
      WRITE (6, 100) 'CUBE', QUAD(CUBE, 0.0, 2.0, 50)
      WRITE (6, 100) 'SIN', QUAD(SIN, 0.0, 3.14159265, 50)
      WRITE (6, 100) 'VIA TOTAL', TOTAL(CUBE, 1.0, 3.0)
  100 FORMAT (1X, A, F14.6)
C     A SUBROUTINE PASSED, CALLED FOR EACH ELEMENT
      DO 10 I = 1, 4
         W(I) = REAL(I) * 1.5
   10 CONTINUE
      CALL EACH(SHOWIT, W, 4)
      CALL EACH(TWICE, W, 4)
      CALL EACH(SHOWIT, W, 4)
C     ALTERNATE RETURNS
      DO 20 I = -1, 1
         CALL SIGN3(I, *21, *22)
         WRITE (6, 101) I, 'POSITIVE'
         GO TO 20
   21    WRITE (6, 101) I, 'NEGATIVE'
         GO TO 20
   22    WRITE (6, 101) I, 'ZERO'
   20 CONTINUE
  101 FORMAT (1X, I3, 1X, A)
C     A SINGLE VARIABLE AND AN EXPRESSION PASSED AS ARRAYS
      X = 2.0
      CALL ZERO1(X, 1)
      WRITE (6, 102) 'AFTER ZERO1', X
      CX = 7.0
      CALL ADD1(CX)
      WRITE (6, 102) 'COMMON SCALAR', CX
      WRITE (6, 102) 'SUM OF ONE', SUMA(3.5, 1)
  102 FORMAT (1X, A, F8.2)
C     A REAL ARRAY USED AS INTEGER WORKSPACE, AND THE OTHER WAY ROUND
      CALL FILLI(W, 4)
      WRITE (6, 103) (W(I), I = 1, 4)
      CALL FILLR(IW, 4)
      WRITE (6, 104) IW
      K = 0
      CALL FILLI(W(3), 2)
      WRITE (6, 103) W
  103 FORMAT (1X, 4Z10)
  104 FORMAT (1X, 4Z10)
C     CHARACTER*(*) FUNCTION: LENGTH FROM THE CALLER
      S = PAD('AB', '*')
      WRITE (6, 105) S, PAD('XYZ', '-')
  105 FORMAT (1X, '[', A, '] [', A, ']')
      END
C
      REAL FUNCTION SQUARE(X)
      REAL X
      SQUARE = X * X
      END
C
      REAL FUNCTION CUBE(X)
      REAL X
      CUBE = X * X * X
      END
C
      REAL FUNCTION QUAD(F, A, B, N)
C     MIDPOINT RULE
      REAL F, A, B, H, S
      INTEGER N, I
      H = (B - A) / REAL(N)
      S = 0.0
      DO 10 I = 1, N
         S = S + F(A + (REAL(I) - 0.5) * H)
   10 CONTINUE
      QUAD = S * H
      END
C
      REAL FUNCTION TOTAL(G, A, B)
      EXTERNAL G
      REAL G, A, B, QUAD
      TOTAL = QUAD(G, A, B, 20) + G(B)
      END
C
      SUBROUTINE EACH(P, V, N)
      INTEGER N, I
      REAL V(N)
      DO 10 I = 1, N
         CALL P(V(I), I)
   10 CONTINUE
      END
C
      SUBROUTINE SHOWIT(X, I)
      REAL X
      INTEGER I
      WRITE (6, 100) I, X
  100 FORMAT (1X, 'ELEMENT', I3, F8.2)
      END
C
      SUBROUTINE TWICE(X, I)
      REAL X
      INTEGER I
      X = X * 2.0
      END
C
      SUBROUTINE SIGN3(I, *, *)
      INTEGER I
      IF (I .LT. 0) RETURN 1
      IF (I .EQ. 0) RETURN 2
      RETURN
      END
C
      SUBROUTINE ZERO1(A, N)
      INTEGER N, I
      REAL A(N)
      DO 10 I = 1, N
         A(I) = 0.0
   10 CONTINUE
      END
C
      SUBROUTINE ADD1(A)
      REAL A(1)
      A(1) = A(1) + 1.0
      END
C
      REAL FUNCTION SUMA(A, N)
      INTEGER N, I
      REAL A(N)
      SUMA = 0.0
      DO 10 I = 1, N
         SUMA = SUMA + A(I)
   10 CONTINUE
      END
C
      SUBROUTINE FILLI(IA, N)
      INTEGER N, IA(N), I
      DO 10 I = 1, N
         IA(I) = I * 65536 + I
   10 CONTINUE
      END
C
      SUBROUTINE FILLR(A, N)
      INTEGER N, I
      REAL A(N)
      DO 10 I = 1, N
         A(I) = REAL(I) / 8.0
   10 CONTINUE
      END
C
      CHARACTER*(*) FUNCTION PAD(T, C)
      CHARACTER*(*) T, C
      INTEGER I
      PAD = T
      DO 10 I = LEN(T) + 1, LEN(PAD)
         PAD(I:I) = C
   10 CONTINUE
      END
