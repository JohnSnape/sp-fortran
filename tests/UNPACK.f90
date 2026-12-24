program up
  implicit none
  integer :: a(2, 3), f(2, 3), v(3), i
  real :: x(5), y(5), w(2)
  logical :: m(2, 3)
  integer, allocatable :: g(:)
  v = [10, 20, 30]
  m = reshape([.true., .false., .true., .false., .false., .true.], [2, 3])
  a = unpack(v, m, 0)
  print '(3I4)', a(1, :), a(2, :)
  f = reshape([1, 2, 3, 4, 5, 6], [2, 3])
  a = unpack(v, m, f)
  print '(3I4)', a(1, :), a(2, :)
  x = [1.0, -2.0, 3.0, -4.0, 5.0]
  w = [0.5, 0.25]
  y = unpack(w, x < 0.0, x)
  print '(5F6.2)', y
  y = unpack([9.0, 8.0, 7.0], x > 0.0, -1.0)
  print '(5F6.2)', y
  y = unpack(pack(x, x > 0.0) * 2.0, x > 0.0, 0.0)
  print '(5F6.2)', y
  allocate (g(6))
  g = unpack(v, [.false., .true., .false., .true., .true., .false.], -1) + 1
  print *, g
  print *, sum(unpack(v, m, 100))
  print *, unpack([1, 2], [.true., .true.], [0, 0])
end program up
