! WHERE (statement, block, ELSEWHERE with and without a mask) and FORALL (statement, block, several
! indices, a step, a mask), including FORALL assignments that read what they write, arrays of
! CHARACTER and of derived types, allocatable and dummy arrays, and an array named WHERE.
program wheretest
  call part1
  call part2
end program wheretest

subroutine part1
  implicit none
  integer :: a(6), b(6), i
  real :: x(5), y(5), m(3,3)
  integer :: n
  a = [3, -1, 4, -1, 5, -9]
  b = 0
  where (a > 0) b = a * 10
  print *, b
  where (a < 0)
     b = -1
     a = 0
  elsewhere
     b = b + 1
  end where
  print *, a
  print *, b
  b = [2, 0, 4, 0, 5, 0]
  a = 100
  where (b /= 0) a = a / b
  print *, a
  where (a > 30)
     b = 1
  elsewhere (a > 20)
     b = 2
  elsewhere
     b = 3
  end where
  print *, b
  x = [1.0, 4.0, 9.0, 16.0, 25.0]
  y = 0
  where (x > 3.0 .and. x < 20.0) y = sqrt(x)
  print *, y
  where (x(2:4) > 5.0) y(2:4) = -1
  print *, y
  forall (i = 1:5) x(i) = i * i
  print *, x
  forall (i = 2:5) x(i) = x(i - 1)
  print *, x
  forall (i = 1:3, j = 1:3) m(i, j) = 10 * i + j
  print *, m
  forall (i = 1:3, j = 1:3, i /= j) m(i, j) = 0
  print *, m
  n = 4
  forall (i = 1:n)
     a(i) = i
     b(i) = a(i) * 2
  end forall
  print *, a, b
  forall (i = 1:6:2) a(i) = -i
  print *, a, i
end subroutine part1

subroutine part2
  implicit none
  integer, allocatable :: v(:)
  character(len=2) :: c(4)
  type pt
     integer :: n
  end type
  type(pt) :: p(3)
  integer :: i, where(2)
  allocate(v(5))
  v = [5, 4, 3, 2, 1]
  where (v > 2) v = v * 2
  print *, v
  where (v == 4) v = 0
  if (v(1) > 0) then
     where (v > 5) v = 1
  end if
  print *, v
  c(1) = 'aa'
  c(2) = 'bb'
  c(3) = 'cc'
  c(4) = 'dd'
  forall (i = 2:4) c(i) = c(i - 1)
  print *, c
  do i = 1, 3
     p(i)%n = i
  end do
  forall (i = 1:2) p(i + 1) = p(i)
  print *, p(1)%n, p(2)%n, p(3)%n
  where(1) = 5
  where(2) = 6
  print *, where
  call sub(v, 5)
end subroutine part2

subroutine sub(v, n)
  integer :: n, v(n), i
  where (v > 0) v = -v
  forall (i = 1:n) v(i) = v(i) * 2
  print *, v
end subroutine sub
