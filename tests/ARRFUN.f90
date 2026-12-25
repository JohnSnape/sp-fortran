program sp
  implicit none
  integer :: m(2, 3), m2(2, 3), v(5), w(5), i
  real :: x(4), y(4)
  m = reshape([1, 2, 3, 4, 5, 6], [2, 3])
  v = [3, 9, 2, 9, 1]
  print '(3I4)', sum(m, 1)
  print '(2I4)', sum(m, dim=2)
  print '(3I4)', maxval(m, 1)
  print '(2I4)', minval(m, 2)
  print '(3I4)', product(m, 1)
  print *, sum(m, m > 2), sum(m, mask=m > 2), maxval(m, mask=m < 5), minval(m, m > 2)
  print '(3I4)', sum(m, 1, m > 2)
  print '(3I4)', sum(m, mask=m > 2, dim=1)
  print '(3I4)', count(m > 2, 1)
  print '(2I4)', count(m > 2, dim=2)
  print '(3L2)', any(m > 5, 1)
  print '(2L2)', all(m > 1, 2)
  print '(I3)', maxloc(v)
  print *, maxloc(v, 1), minloc(v, 1), maxloc(v, mask=v < 9, dim=1)
  print '(2I3)', maxloc(m)
  print '(2I3)', minloc(m)
  print '(2I3)', shape(m)
  print '(I3)', shape(v)
  print *, size(v + v), size(m * 2), size(m * 2, 2), size(pack(v, v > 2)), size(pack(v, v > 2, [0, 0, 0, 0, 0, 0]))
  w = merge(v, -v, v > 2)
  print '(5I3)', w
  print '(5I3)', merge(v, 0, v > 2)
  print *, merge(1.5, 2.5, .true.), merge(1, 2, v(1) > 5)
  x = [1.0, -2.0, 3.0, -4.0]
  y = merge(x, 0.0, x > 0.0)
  print '(4F5.1)', y
  m2 = reshape([1, 2, 3, 4, 5, 6], [2, 3], order=[2, 1])
  print '(3I3)', m2(1, :), m2(2, :)
  print '(5I3)', cshift(v, shift=1)
  print '(5I3)', eoshift(v, shift=-1, boundary=0)
  print '(5I3)', eoshift(v, 1, dim=1)
  print *, sum(spread(source=v, dim=1, ncopies=2))
  print '(3I3)', pack(v, mask=v > 2)
  print *, size(array=v)
end program sp
