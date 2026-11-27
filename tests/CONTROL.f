C     CONTROL.F - LOOPS, BRANCHES, SUBPROGRAMS
      PROGRAM CONTRL
      INTEGER I, J, K, N, M(3,4), ISUM, NEXT, IFACT
      REAL X, Y, A(10), F, G
      CHARACTER*12 WORD
      LOGICAL FOUND
      F(X) = X*X + 1.0
      G(X, Y) = F(X) - Y
C
C     DO LOOPS: STEPS, ZERO TRIPS, FINAL VALUE OF THE VARIABLE
      DO 10 I = 10, 1, -3
         WRITE (6, 900) 'DOWN', I
   10 CONTINUE
      WRITE (6, 900) 'AFTER', I
      DO 11 I = 5, 1
         WRITE (6, 900) 'NEVER', I
   11 CONTINUE
      WRITE (6, 900) 'ZERO TRIP LEAVES', I
      N = 0
      DO 12 X = 0.0, 1.0, 0.25
         N = N + 1
   12 CONTINUE
      WRITE (6, 901) 'REAL DO', N, X
C     NESTED LOOPS SHARING A LABEL, CYCLE BY GOTO TO THE LABEL
      ISUM = 0
      DO 20 I = 1, 3
      DO 20 J = 1, 4
         M(I,J) = 10*I + J
         IF (J .EQ. 2) GO TO 20
         ISUM = ISUM + M(I,J)
   20 CONTINUE
      WRITE (6, 900) 'NESTED SUM', ISUM
      WRITE (6, 902) ((M(I,J), J = 1, 4), I = 1, 3)
C     LEAVING A LOOP EARLY
      DO 30 I = 1, 100
         IF (I*I .GT. 50) GO TO 31
   30 CONTINUE
   31 WRITE (6, 900) 'FIRST SQUARE OVER 50 AT', I
C     DO WHILE AND END DO
      K = 1
      DO WHILE (K .LT. 1000)
         K = K * 3
      END DO
      WRITE (6, 900) 'DO WHILE', K
      DO I = 1, 3
         DO 35, J = 1, 2
            K = K + I*J
   35    CONTINUE
      END DO
      WRITE (6, 900) 'END DO', K
C     BLOCK IF / ELSE IF / ELSE
      DO 40 I = -1, 3
         IF (I .LT. 0) THEN
            WORD = 'NEGATIVE'
         ELSE IF (I .EQ. 0) THEN
            WORD = 'ZERO'
         ELSE IF (I .EQ. 1 .OR. I .EQ. 2) THEN
            WORD = 'SMALL'
            IF (I .EQ. 2) WORD = 'TWO'
         ELSE
            WORD = 'BIG'
         END IF
         WRITE (6, 903) I, WORD
   40 CONTINUE
C     COMPUTED AND ASSIGNED GO TO, ARITHMETIC IF
      DO 50 I = 0, 4
         GO TO (51, 52, 53) I
         WRITE (6, 900) 'OUT OF RANGE', I
         GO TO 50
   51    WRITE (6, 900) 'ONE'
         GO TO 50
   52    WRITE (6, 900) 'TWO'
         GO TO 50
   53    WRITE (6, 900) 'THREE'
   50 CONTINUE
      ASSIGN 61 TO NEXT
      GO TO NEXT, (60, 61)
   60 WRITE (6, 900) 'WRONG'
   61 WRITE (6, 900) 'ASSIGNED GO TO'
      DO 65 I = -1, 1
         IF (I - 0) 62, 63, 64
   62    WRITE (6, 900) 'ARITH NEG', I
         GO TO 65
   63    WRITE (6, 900) 'ARITH ZERO', I
         GO TO 65
   64    WRITE (6, 900) 'ARITH POS', I
   65 CONTINUE
C     STATEMENT FUNCTIONS
      WRITE (6, 904) F(2.0), G(3.0, 1.5), F(F(1.0))
C     SUBROUTINES AND FUNCTIONS, ARRAYS, ADJUSTABLE BOUNDS
      DO 70 I = 1, 10
         A(I) = REAL(I)
   70 CONTINUE
      CALL SCALE(A, 10, 2.0)
      WRITE (6, 905) A
      CALL SCALE(A(6), 5, 0.5)
      WRITE (6, 905) A
      WRITE (6, 900) 'FACTORIAL 10', IFACT(10)
      CALL SHOW(M, 3, 4)
      CALL TWICE(M(1,3), 3)
      CALL SHOW(M, 3, 4)
      FOUND = .FALSE.
      CALL FIND('HAYSTACK WITH NEEDLE', 'NEEDLE', FOUND, K)
      WRITE (6, 906) FOUND, K
      CALL COUNT
      CALL COUNT
      CALL COUNT
      STOP
  900 FORMAT (1X, A, I6)
  901 FORMAT (1X, A, I4, F8.3)
  902 FORMAT (1X, 4I4)
  903 FORMAT (1X, I3, 1X, A)
  904 FORMAT (1X, 3F10.4)
  905 FORMAT (1X, 10F6.2)
  906 FORMAT (1X, L2, I4)
      END
C
      SUBROUTINE SCALE(V, N, S)
      INTEGER N, I
      REAL V(N), S
      DO 10 I = 1, N
         V(I) = V(I) * S
   10 CONTINUE
      END
C
      INTEGER FUNCTION IFACT(N)
      INTEGER N, I
      IFACT = 1
      DO 10 I = 2, N
         IFACT = IFACT * I
   10 CONTINUE
      RETURN
      END
C
      SUBROUTINE SHOW(M, LD, N)
      INTEGER LD, N, M(LD, N), I, J
      DO 10 I = 1, LD
         WRITE (6, 100) (M(I,J), J = 1, N)
   10 CONTINUE
  100 FORMAT (1X, 'ROW', 6I5)
      END
C
      SUBROUTINE TWICE(V, N)
      INTEGER N, V(N), I
      DO 10 I = 1, N
         V(I) = V(I) * 2
   10 CONTINUE
      END
C
      SUBROUTINE FIND(HAY, PIN, FOUND, AT)
      CHARACTER*(*) HAY, PIN
      LOGICAL FOUND
      INTEGER AT
      AT = INDEX(HAY, PIN)
      FOUND = AT .GT. 0
      WRITE (6, 100) LEN(HAY), LEN(PIN), HAY(AT:AT+LEN(PIN)-1)
  100 FORMAT (1X, 2I4, 1X, A)
      END
C
      SUBROUTINE COUNT
      INTEGER CALLS
      SAVE CALLS
      DATA CALLS /0/
      CALLS = CALLS + 1
      WRITE (6, 100) CALLS
  100 FORMAT (1X, 'COUNT CALLED', I3, ' TIMES')
      END
