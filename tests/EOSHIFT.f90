program sp
  implicit none
  integer :: v(5), m(3, 3), k
  real :: x(3)
  logical :: l(3)
  integer, allocatable :: g(:)
  v = [1, 2, 3, 4, 5]
  print '(5I3)', eoshift(v, 1)
  print '(5I3)', eoshift(v, -1)
  print '(5I3)', eoshift(v, 2, 9)
  print '(5I3)', eoshift(v, -2, 9)
  print '(5I3)', eoshift(v, 7, 9)
  k = 1
  print '(5I3)', eoshift(v, k, -1)
  print '(5I3)', eoshift(v, 1) + eoshift(v, -1)
  print '(5I3)', eoshift(2 * v, 1, 0)
  m = reshape([1, 2, 3, 4, 5, 6, 7, 8, 9], [3, 3])
  print '(3I3)', eoshift(m, 1)
  print '(3I3)', eoshift(m, 1, 0, 2)
  print '(3I3)', eoshift(m, -1, 7, 2)
  x = [1.5, 2.5, 3.5]
  print '(3F5.1)', eoshift(x, 1, 0.5)
  l = [.true., .false., .false.]
  print '(3L2)', eoshift(l, 1)
  print '(3L2)', eoshift(l, -1, .true.)
  allocate (g(4))
  g = eoshift([10, 20, 30, 40], -1)
  print '(4I4)', g
  v = eoshift(v, 2)
  print '(5I3)', v
end program sp
