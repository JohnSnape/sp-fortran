C     FORMATS.F - EDIT DESCRIPTORS AND LIST-DIRECTED OUTPUT
      PROGRAM FORMAT
      INTEGER I, K(6)
      REAL X, V(8)
      DOUBLE PRECISION D
      LOGICAL L1, L2
      CHARACTER*8 S
      CHARACTER*12 FMT
      DATA K /0, 1, -1, 12345, -999999, 2147483647/
      DATA V /0.0, 1.0, -1.5, 0.001234, 123456.7, 1.0E-10, 9.9999E20,
     &        -0.000049/
C
C     INTEGER EDITING
      WRITE (6, 100) (K(I), I = 1, 6)
  100 FORMAT (1X, 6I12)
      WRITE (6, 101) (K(I), I = 1, 6)
  101 FORMAT (1X, 6I8.4)
      WRITE (6, 102) 5, -5, 123456, 0, 0
  102 FORMAT (1X, I1, I2, I3, '|', I4.0, I5.0)
C     F EDITING
      DO 10 I = 1, 8
         WRITE (6, 110) V(I), V(I), V(I), V(I)
   10 CONTINUE
  110 FORMAT (1X, F10.3, F12.6, F8.0, F5.1)
C     E AND D EDITING
      DO 20 I = 1, 8
         WRITE (6, 120) V(I), V(I), V(I)
   20 CONTINUE
  120 FORMAT (1X, E12.4, E15.7E3, 1PE12.4)
      D = 3.14159265358979D0
      WRITE (6, 121) D, D, -D, D*1.0D100
  121 FORMAT (1X, D25.16, D12.3, E14.6, E12.3)
C     G EDITING ACROSS MAGNITUDES
      X = 0.0123456
      DO 30 I = 1, 9
         WRITE (6, 130) X, X, -X
         X = X * 10.0
   30 CONTINUE
  130 FORMAT (1X, G14.6, G12.3, G15.5E3)
      WRITE (6, 131) 0.0, 1.0E-5
  131 FORMAT (1X, 2G12.4)
C     SCALE FACTOR, SIGN CONTROL
      X = 123.456
      WRITE (6, 140) X, X, X, X, X
  140 FORMAT (1X, -2PF12.4, 2PF12.4, 0PF12.4, 2PE14.5, -1PE14.5)
      WRITE (6, 141) 1, 2.5, -3, 4.0
  141 FORMAT (1X, SP, I5, F8.2, SS, I5, F8.2)
C     LOGICAL, CHARACTER, HEX, OCTAL
      L1 = .TRUE.
      L2 = .FALSE.
      S = 'ABCDEFGH'
      WRITE (6, 150) L1, L2, L1, S, S, S
  150 FORMAT (1X, L1, L3, L6, 1X, A, '|', A4, '|', A12, '|')
      WRITE (6, 151) 255, 255, 4096, -1, 255
  151 FORMAT (1X, Z4, Z8.6, O8, Z10, O4)
C     POSITIONING: X, T, TL, TR, SLASH, COLON
      WRITE (6, 160) 1, 2, 3
  160 FORMAT (1X, I3, 5X, I3, T30, I3, TL10, 'BACK', TR3, 'FWD')
      WRITE (6, 161) 1, 2
  161 FORMAT (1X, 'FIRST', I3 / 1X, 'SECOND', I3 // 1X, 'AFTER BLANK')
      WRITE (6, 162) 7
  162 FORMAT (1X, 'COLON', I3 :, ' NOT PRINTED', I3)
      WRITE (6, 163)
  163 FORMAT (1X, 11HHOLLERITH X, 4H'Q' , 'IT''S')
C     REVERSION AND NESTED GROUPS
      WRITE (6, 170) (K(I), I = 1, 6)
  170 FORMAT (1X, 'R', 2(I4, ','), /, (1X, 'S', I6))
      WRITE (6, 171) (V(I), I = 1, 5)
  171 FORMAT (1X, 2(F6.2, 2(' <', F5.1, '>')))
C     STARS WHEN IT DOESN'T FIT
      WRITE (6, 180) 12345, 123.456, -0.5, 1.0E30
  180 FORMAT (1X, I3, F5.2, F3.1, E8.2)
C     FORMAT IN A CHARACTER CONSTANT AND A VARIABLE
      WRITE (6, '(1X, A, I5)') 'INLINE', 42
      FMT = '(1X,F6.2)'
      WRITE (6, FMT) 2.5
C     LIST-DIRECTED OUTPUT
      WRITE (6, *) 'INTS', 0, 1, -1, 2147483647, -2147483647
      WRITE (6, *) 'REALS', V
      WRITE (6, *) 'DOUBLES', D, -D, 1.0D-300, 123456789.0D0
      WRITE (6, *) 'MORE', 0.1, 100.0, 1.0E9, 1.0E10, 0.0001, 0.00001
      WRITE (6, *) 'LOGICAL', L1, L2, 'CHARS', S
      WRITE (6, *) 'COMPLEX', (1.5, -2.0), CMPLX(0.0, 3.0)
      PRINT *, 'LONG', (I*1.5, I = 1, 20)
      PRINT 190, 3
  190 FORMAT (' PRINT', I3)
      END
