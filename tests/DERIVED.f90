! Derived types: components, nesting, arrays of types, array components, default values,
! structure constructors, whole-value assignment, procedure arguments and results,
! module variables, list-directed I/O of components.
program derived
  implicit none
  type point
     real :: x, y
  end type point
  type shape
     character(len=8) :: name
     integer :: n = 3
     type(point) :: center
     real :: w(3)
  end type shape
  type(point) :: p, q
  type(shape) :: s
  type(point) :: pts(3)
  integer :: i
  p%x = 1.5
  p%y = 2.5
  q = p
  q%x = q%x + 10
  print *, p%x, p%y, q%x, q%y
  s%name = 'tri'
  s%center = point(4.0, 5.0)
  s%center%y = s%center%y * 2
  do i = 1, 3
     s%w(i) = i * 0.5
     pts(i)%x = i
     pts(i)%y = i * i
  end do
  print *, s%name, s%n, s%center%x, s%center%y
  print *, s%w
  print *, pts(2)%x, pts(3)%y
  print *, p
  print *, dist(p, q), midpoint(p, q)%x
  call part2
  call part3
contains
  real function dist(a, b)
    type(point) :: a, b
    dist = sqrt((a%x - b%x)**2 + (a%y - b%y)**2)
  end function dist
  type(point) function midpoint(a, b)
    type(point) :: a, b
    midpoint%x = (a%x + b%x) / 2
    midpoint%y = (a%y + b%y) / 2
  end function midpoint
end program derived

module geometry
  implicit none
  integer, parameter :: maxp = 4
  type vec
     real :: x = 0.0, y = 0.0
  end type vec
  type polygon
     character(len=10) :: label
     integer :: n
     type(vec) :: v(maxp)
  end type polygon
  type(polygon) :: current
  integer :: made = 0
contains
  subroutine add_vertex(poly, x, y)
    type(polygon), intent(inout) :: poly
    real, intent(in) :: x, y
    poly%n = poly%n + 1
    poly%v(poly%n) = vec(x, y)
    made = made + 1
  end subroutine add_vertex
  real function perimeter(poly)
    type(polygon) :: poly
    integer :: i, j
    perimeter = 0
    do i = 1, poly%n
       j = i + 1
       if (j > poly%n) j = 1
       perimeter = perimeter + sqrt((poly%v(j)%x - poly%v(i)%x)**2 + (poly%v(j)%y - poly%v(i)%y)**2)
    end do
  end function perimeter
  subroutine shift(vs, k, dx)
    integer :: k
    type(vec) :: vs(k)
    real :: dx
    integer :: i
    do i = 1, k
       vs(i)%x = vs(i)%x + dx
    end do
  end subroutine shift
end module geometry

subroutine part2
  use geometry
  implicit none
  type(polygon) :: sq
  type(vec) :: pts(3), tmp
  integer :: i
  sq%label = 'square'
  sq%n = 0
  call add_vertex(sq, 0.0, 0.0)
  call add_vertex(sq, 2.0, 0.0)
  call add_vertex(sq, 2.0, 2.0)
  call add_vertex(sq, 0.0, 2.0)
  print *, sq%label, sq%n, perimeter(sq), made
  current = sq
  current%label = 'copy'
  print *, sq%label, current%label, current%v(3)%x
  print *, pts(1)%x, pts(2)%y
  do i = 1, 3
     pts(i) = vec(real(i), real(i) * 2)
  end do
  call shift(pts, 3, 10.0)
  tmp = pts(1)
  pts(1) = pts(3)
  pts(3) = tmp
  print *, (pts(i)%x, i = 1, 3)
  call shift(current%v, 2, 100.0)
  print *, current%v(1)%x, current%v(2)%x, current%v(3)%x
  call report
contains
  subroutine report
    print *, 'in report', made, sq%n, tmp%x
    tmp%x = -1
  end subroutine report
end subroutine part2

subroutine part3
  type rec
     character(len=6) :: name
     integer :: age
     real :: score(2)
  end type
  type(rec) :: r, list(2)
  read *, r%name, r%age, r%score
  print *, r%name, r%age, r%score(2)
  list(2) = r
  list(1)%name = 'first'
  print *, list(1)%name, list(2)%name, list(2)%age
  print *, list(2)
end subroutine part3
