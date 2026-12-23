program rs
  implicit none
  integer :: a(2, 3), b(3, 2), v(6), w(2, 2), i
  real :: x(2, 2), y(4)
  double precision :: d(2, 3)
  logical :: m(2, 2)
  integer, allocatable :: g(:, :)
  integer, parameter :: n = 3
  a = reshape([1, 2, 3, 4, 5, 6], [2, 3])
  print '(3I3)', a(1, :), a(2, :)
  v = [10, 20, 30, 40, 50, 60]
  b = reshape(v, [3, 2])
  print '(2I4)', b(1, :), b(2, :), b(3, :)
  a = reshape(v, (/ 2, n /))
  print '(3I4)', a(1, :), a(2, :)
  w = reshape([7, 8], [2, 2], [0])
  print '(2I3)', w(1, :), w(2, :)
  w = reshape([1, 2, 3, 4, 5, 6, 7], [2, 2])
  print '(2I3)', w(1, :), w(2, :)
  y = [1.0, 2.0, 3.0, 4.0]
  x = reshape(y * 2.0, [2, 2])
  print '(2F5.1)', x(1, :), x(2, :)
  print *, sum(reshape(v, [3, 2]) + 1)
  d = reshape([1.0d0, 2.0d0], [2, 3], [9.0d0, 8.0d0])
  print '(3F5.1)', d(1, :), d(2, :)
  m = reshape([.true., .false., .false., .true.], [2, 2])
  print *, m
  allocate (g(3, 2))
  g = reshape(a, [3, 2]) + 100
  print '(2I4)', g(1, :), g(2, :), g(3, :)
  print *, reshape(a, [6])
  v = reshape(transpose(a), [6])
  print '(6I4)', v
end program rs
