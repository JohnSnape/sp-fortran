C     INPUT.F - LIST-DIRECTED AND FORMATTED READ FROM STANDARD INPUT
      PROGRAM INPUT
      INTEGER I, J, K, N, IA(5)
      REAL X, Y, A(4)
      DOUBLE PRECISION D
      CHARACTER*10 S, T
      LOGICAL L, M
      COMPLEX C
C     LIST-DIRECTED
      READ (5, *) I, J, K
      WRITE (6, 100) 'INTS', I, J, K
      READ (5, *) X, Y, D
      WRITE (6, 101) 'REALS', X, Y, D
      READ (5, *) S, T
      WRITE (6, 102) 'STRINGS', S, T
      READ (5, *) L, M, C
      WRITE (6, 103) L, M, C
      READ (5, *) IA
      WRITE (6, 100) 'REPEATS', IA
      IA(4) = -1
      IA(5) = -1
      READ (5, *) (IA(N), N = 1, 5)
      WRITE (6, 100) 'SLASH', IA
      READ *, N, (A(I), I = 1, N)
      WRITE (6, 101) 'COUNTED', A
C     FORMATTED
      READ (5, 200) I, X, S
      WRITE (6, 104) I, X, S
      READ (5, 201) I, J, X, Y
      WRITE (6, 105) I, J, X, Y
      READ (5, 202) I, J
      WRITE (6, 100) 'BZ', I, J
C     READ UNTIL END OF FILE
      N = 0
   10 READ (5, *, END=20) X
      N = N + 1
      WRITE (6, 101) 'LINE', X
      GO TO 10
   20 WRITE (6, 100) 'END AFTER', N
  100 FORMAT (1X, A, 5I8)
  101 FORMAT (1X, A, 4F12.5)
  102 FORMAT (1X, A, ' [', A, '] [', A, ']')
  103 FORMAT (1X, 2L2, 2F8.3)
  104 FORMAT (1X, I6, 1X, F10.4, 1X, A)
  105 FORMAT (1X, 2I6, 2F10.4)
  200 FORMAT (I5, F8.3, A10)
  201 FORMAT (2I3, 2F6.2)
  202 FORMAT (BZ, I5, BN, I5)
      END
