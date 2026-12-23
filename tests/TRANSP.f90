subroutine flip(n, m, a, b)
  implicit none
  integer, intent(in) :: n, m
  integer, intent(in) :: a(n, m)
  integer, intent(out) :: b(m, n)
  b = transpose(a)
end subroutine flip

program tr
  implicit none
  integer :: a(2, 3), b(3, 2), c(3, 3), d(2, 2)
  real :: x(2, 2)
  logical :: m(2, 3), n(3, 2)
  double precision :: p(2, 2)
  integer, allocatable :: g(:, :)
  a(1, :) = [1, 2, 3]
  a(2, :) = [4, 5, 6]
  b = transpose(a)
  print '(2I4)', b(1, :), b(2, :), b(3, :)
  c = matmul(b, a)
  print '(3I4)', c(1, :), c(2, :), c(3, :)
  call flip(2, 3, a, b)
  print '(2I4)', b(3, :)
  x(1, :) = [1.0, 2.0]
  x(2, :) = [3.0, 4.0]
  x = transpose(x)
  print '(2F5.1)', x(1, :), x(2, :)
  print *, sum(transpose(a) * 2)
  m = a > 3
  n = transpose(m)
  print *, n
  allocate (g(3, 2))
  g = transpose(a) + 10
  print '(2I4)', g(1, :), g(3, :)
  p(1, :) = [1.0d0, 2.0d0]
  p(2, :) = [3.0d0, 4.0d0]
  print '(2F5.1)', transpose(p)
  d = a(:, 1:2)
  d = transpose(d)
  print '(2I4)', d
end program tr
