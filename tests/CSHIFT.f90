program sp
  implicit none
  integer :: v(5), m(3, 3), k, i
  real :: x(3)
  logical :: l(3)
  integer, allocatable :: g(:)
  v = [1, 2, 3, 4, 5]
  print '(5I3)', cshift(v, 1)
  print '(5I3)', cshift(v, -1)
  print '(5I3)', cshift(v, 7)
  k = 2
  print '(5I3)', cshift(v, k)
  print '(5I3)', cshift(v, 1) + cshift(v, -1)
  print *, sum(cshift(v, 1) - v)
  print '(5I3)', cshift(2 * v, 2)
  m = reshape([1, 2, 3, 4, 5, 6, 7, 8, 9], [3, 3])
  print '(3I3)', cshift(m, 1)
  print '(3I3)', cshift(m, 1, 2)
  print '(3I3)', cshift(m, -1, 2)
  x = [1.5, 2.5, 3.5]
  print '(3F5.1)', cshift(x, 1) * 2.0
  l = [.true., .false., .false.]
  print '(3L2)', cshift(l, 1)
  allocate (g(4))
  g = cshift([10, 20, 30, 40], -1)
  print '(4I4)', g
  v = cshift(v, 2)
  print '(5I3)', v
end program sp
