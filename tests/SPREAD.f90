program sp
  implicit none
  integer :: v(3), a(3, 2), b(2, 3), m(2, 2), k, i
  integer :: c(2, 2, 3)
  real :: x(4), y(2, 4), z(3)
  logical :: l(2, 2)
  integer, allocatable :: g(:, :)
  v = [1, 2, 3]
  a = spread(v, 2, 2)
  print '(2I3)', a(1, :), a(2, :), a(3, :)
  b = spread(v, 1, 2)
  print '(3I3)', b(1, :), b(2, :)
  k = 3
  b = spread([5, 6], 2, k)
  print '(3I3)', b(1, :), b(2, :)
  x = spread(1.5, 1, 4)
  print '(4F5.1)', x
  y = spread(x, 1, 2) * 2.0
  print '(4F5.1)', y(1, :), y(2, :)
  z = [1.0, 2.0, 3.0]
  print *, sum(spread(z, 2, 4))
  m = reshape([1, 2, 3, 4], [2, 2])
  c = spread(m, 3, 3)
  print '(4I3)', c(:, :, 1), c(:, :, 3)
  print '(4I3)', spread(m, 1, 2)
  l = spread([.true., .false.], 1, 2)
  print *, l
  allocate (g(3, 4))
  g = spread(v, 2, 4) + spread([10, 20, 30, 40], 1, 3)
  print '(4I4)', g(1, :), g(2, :), g(3, :)
  print '(3I3)', spread(0, 1, 3)
end program sp
