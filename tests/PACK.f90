program pk
  implicit none
  integer :: a(2, 3), v(6), w(4), n, i
  real :: x(5), y(5), r(3)
  logical :: m(2, 3)
  integer, allocatable :: g(:)
  v = [3, -1, 4, -1, 5, -9]
  w = pack(v, v > 0, [0, 0, 0, 0])
  print '(4I3)', w
  print *, pack(v, v < 0)
  a = reshape(v, [2, 3])
  m = a > 2
  print *, pack(a, m)
  print *, sum(pack(a, a /= 0))
  x = [1.5, -2.0, 3.5, 0.0, 7.0]
  r = pack(x, x > 1.0)
  print '(3F5.1)', r
  y = 0.0
  y(1:3) = pack(x, x > 1.0) * 2.0
  print '(5F5.1)', y
  print *, sum(pack(x, x > 0.0))
  allocate (g(5))
  g = pack(v, mod(v, 2) /= 0) + 1
  print *, g
  w = [1, 2, 3, 4]
  w(1:2) = pack(w, [.false., .true., .false., .true.])
  print '(4I3)', w
  n = count(v > 0)
  print *, n
  print *, pack(v, .not. (v > 0), [7, 7, 7, 7, 7, 7])
end program pk
