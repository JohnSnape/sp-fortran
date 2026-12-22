! Whole-array arithmetic: array assignment, expressions, elemental intrinsics, array constructors,
! SUM PRODUCT MAXVAL MINVAL COUNT ANY ALL DOT_PRODUCT, arrays of types and CHARACTER, I/O of expressions.
program arraytest
  call part1
  call part2
end program arraytest

subroutine part1
  implicit none
  real :: a(5), b(5), c(5)
  integer :: n(4), i
  integer, allocatable :: w(:)
  logical :: big(5)
  do i = 1, 5
     a(i) = i
  end do
  b = 2.0
  c = a * b + 1
  print *, c
  c = sqrt(a) * 0 + abs(-a)
  print *, c
  n = 7
  n = n * n - 1
  print *, n
  print *, sum(a), product(a), maxval(a), minval(a)
  print *, sum(a * a), dot_product(a, b), sqrt(sum(a ** 2))
  big = a > 2.5
  print *, count(big), any(a > 4.5), all(a > 0), count(a > 3)
  print *, a / 2
  allocate(w(3))
  w = 3
  w = w + 1
  print *, w, sum(w)
  a = a - sum(a) / 5
  print *, a
  if (sum(a * a) > 1.0) print *, 'norm big'
  if (any(a < 0)) then
     print *, 'some negative'
  end if
end subroutine part1

subroutine part2
  implicit none
  integer :: v(4), m(2,3), i, j
  real :: x(3)
  type pt
     real :: a
  end type
  type(pt) :: p(2), q(2)
  character(len=3) :: s(2), t(2)
  v = [1, 2, 3, 4]
  print *, v
  v = (/ 10, 20, 30, 40 /) + v
  print *, v, sum([1, 2, 3]), maxval([2.5, 1.0])
  m = 5
  m = m + 1
  print *, m
  print *, sum(m), size(m)
  x = [1.0, 2.0, 3.0] * 2
  print *, x
  p(1)%a = 1
  p(2)%a = 2
  q = p
  p(1)%a = 9
  print *, q(1)%a, q(2)%a, p(1)%a
  s(1) = 'abc'
  s(2) = 'xyz'
  t = s
  s(1) = 'zzz'
  print *, t(1), t(2), s(1)
  print '(3F6.1)', x / 2
  call sub(v, 4)
  write (*, *) x > 3.0
  v = v / 2
  print *, v
end subroutine part2

subroutine sub(a, n)
  integer :: n, a(n), b(4)
  b = a
  a = 0
  print *, b, a, sum(b)
end subroutine sub
