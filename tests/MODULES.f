C     Fortran 90 modules: variables with initial values, constants, module procedures,
C     USE, USE ONLY with a rename, a module using a module, a module after its user.
      PROGRAM MODULES
      USE STATS
      IMPLICIT NONE
      INTEGER I
      DO 10 I = 1, 6
   10 CALL PUSH(REAL(I) * 1.5)
      PRINT *, N, MEAN(), BIG
      PRINT *, MAXN, X(3)
      CALL RESET
      PRINT *, N, X(1)
      PRINT *, VERSION
      PRINT *, TWICE(21)
      CALL GEOMT
      END

      MODULE BASE
      IMPLICIT NONE
      INTEGER, PARAMETER :: MAXN = 10
      INTEGER :: N = 0
      REAL :: X(MAXN)
      CONTAINS
      INTEGER FUNCTION TWICE(K)
      INTEGER K
      TWICE = 2 * K
      END FUNCTION
      END MODULE BASE

      MODULE STATS
      USE BASE
      IMPLICIT NONE
      REAL :: BIG = -1.0E30
      CHARACTER*6 :: VERSION = 'V1.2'
      CONTAINS
      SUBROUTINE PUSH(V)
      REAL V
      N = N + 1
      X(N) = V
      IF (V .GT. BIG) BIG = V
      END SUBROUTINE PUSH
      REAL FUNCTION MEAN()
      INTEGER I
      REAL S
      S = 0
      DO 20 I = 1, N
   20 S = S + X(I)
      MEAN = S / N
      END FUNCTION MEAN
      SUBROUTINE RESET
      N = 0
      X(1) = 0
      BIG = -1.0E30
      END SUBROUTINE RESET
      END MODULE STATS

      MODULE GEOM
      IMPLICIT NONE
      REAL, PARAMETER :: PI = 3.14159
      INTEGER :: COUNT = 0
      REAL :: LAST
      INTEGER, DIMENSION(5) :: TBL
      CHARACTER(LEN=8) :: TAG = 'GEOM'
      CONTAINS
      REAL FUNCTION AREA(R)
      REAL, INTENT(IN) :: R
      COUNT = COUNT + 1
      LAST = PI * R * R
      AREA = LAST
      END FUNCTION AREA
      SUBROUTINE FILL
      INTEGER I
      DO 10 I = 1, 5
   10 TBL(I) = I * COUNT
      END SUBROUTINE FILL
      END MODULE GEOM

      SUBROUTINE GEOMT
      USE GEOM
      IMPLICIT NONE
      REAL A
      A = AREA(2.0)
      A = AREA(1.0)
      PRINT *, A, LAST, COUNT, PI
      CALL FILL
      PRINT *, TBL
      PRINT *, TAG
      CALL SHOW
      END
      SUBROUTINE SHOW
      USE GEOM, ONLY: COUNT, N => TBL
      PRINT *, COUNT, N(2)
      END
