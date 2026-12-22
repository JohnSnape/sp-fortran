C     NAMELIST: WRITE, then READ from standard input (three groups), then WRITE again
      PROGRAM NMLTST
      INTEGER I, K(3), M(2,2)
      REAL X, A(4)
      CHARACTER*8 S, T(2)
      LOGICAL L, LL(3)
      DOUBLE PRECISION D
      COMPLEX Z
      NAMELIST /NL/ I, X, K, M, A, S, T, L, LL, D, Z
      NAMELIST /SMALL/ I, S
      I = 7
      X = 2.5
      K(1) = 1
      K(2) = 2
      K(3) = 3
      M(1,1) = 11
      M(2,1) = 21
      M(1,2) = 12
      M(2,2) = 22
      A(1) = 1.5
      A(2) = 2.5
      A(3) = 3.5
      A(4) = 4.5
      S = 'IT''S'
      T(1) = 'ONE'
      T(2) = 'TWO'
      L = .TRUE.
      LL(1) = .FALSE.
      LL(2) = .TRUE.
      LL(3) = .FALSE.
      D = 1.0D0/3.0D0
      Z = (1.0, -2.0)
      WRITE (*, NL)
      WRITE (6, SMALL)
C     first group: several lines, repeat counts, subscripts, a null value
      READ (*, NL)
      WRITE (*, NL)
C     second group: after a line of junk and another group's name
      READ (5, SMALL)
      WRITE (*, SMALL)
C     the same group again, ended by $END
      READ (5, NML=SMALL)
      WRITE (*, SMALL)
      END
