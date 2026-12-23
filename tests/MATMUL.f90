subroutine prod(n, p, q, r)
  implicit none
  integer, intent(in) :: n
  real, intent(in) :: p(n, n), q(n)
  real, intent(out) :: r(n)
  r = matmul(p, q)
end subroutine prod

program mm
  implicit none
  integer :: a(2, 3), b(3, 2), c(2, 2), v(3), w(2), t(3), i
  real :: x(2, 2), y(2, 2), q(2), r2(2)
  double precision :: d(2, 2), e(2), f(2)
  integer, allocatable :: g(:, :)
  a(1, :) = [1, 2, 3]
  a(2, :) = [4, 5, 6]
  b(:, 1) = [1, 0, 2]
  b(:, 2) = [1, 1, 1]
  c = matmul(a, b)
  print '(2I5)', c(1, :)
  print '(2I5)', c(2, :)
  v = [1, 2, 3]
  w = matmul(a, v)
  print '(2I5)', w
  w = [1, 2]
  t = matmul(w, a)
  print '(3I5)', t
  x(1, :) = [1.0, 2.0]
  x(2, :) = [3.0, 4.0]
  y = matmul(x, x) + 1.0
  print '(2F6.1)', y(1, :), y(2, :)
  print *, sum(matmul(x, x))
  x = matmul(x, x)
  print '(2F6.1)', x(1, :), x(2, :)
  q = [1.0, 1.0]
  call prod(2, x, q, r2)
  print '(2F6.1)', r2
  d(1, :) = [0.5d0, 0.0d0]
  d(2, :) = [0.0d0, 2.0d0]
  e = [4.0d0, 4.0d0]
  f = matmul(d, e)
  print '(2F6.2)', f
  allocate (g(2, 2))
  g = matmul(a, b) * 2
  print '(2I5)', g(1, :)
  print '(2I5)', g(2, :)
  print *, dot_product(matmul(a, v), w)
  print *, matmul(a, b)
end program mm
