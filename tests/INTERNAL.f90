! Internal procedures: host variables seen by CONTAINS procedures, siblings calling
! each other, host arrays and dummies, a module procedure with its own internal ones.
program internal
  implicit none
  integer :: total, n
  real :: a(5)
  character(len=8) :: tag
  integer, parameter :: m = 3
  total = 0
  n = 4
  tag = 'sum'
  call bump(10)
  call bump(5)
  print *, total, tag
  print *, square(7), twice_total()
  call fill
  print *, a(1), a(2), a(5)
  call outer
  print *, total
  call part2
contains
  subroutine bump(k)
    integer, intent(in) :: k
    total = total + k * m
    tag = 'bumped'
  end subroutine bump
  integer function square(x)
    integer :: x
    square = x * x + n
  end function square
  integer function twice_total()
    twice_total = 2 * total
  end function twice_total
  subroutine fill
    integer :: i
    do i = 1, 5
       a(i) = i * 1.5
    end do
  end subroutine fill
  subroutine outer
    call bump(1)
    call inner
  end subroutine outer
  subroutine inner
    total = total + n
  end subroutine inner
end program internal

module tools
  implicit none
  integer :: calls = 0
contains
  subroutine scale(v, n, f)
    integer, intent(in) :: n
    real, intent(inout) :: v(n)
    real, intent(in) :: f
    integer :: i
    do i = 1, n
       call one(i)
    end do
  contains
    subroutine one(k)
      integer :: k
      v(k) = v(k) * f
      calls = calls + 1
    end subroutine one
  end subroutine scale
end module tools

subroutine host(name, x, n)
  use tools
  character(len=*) :: name
  integer :: n
  real :: x(n)
  integer :: i, hits
  hits = 0
  do i = 1, n
     if (above(i)) hits = hits + 1
  end do
  print *, name, hits, count_all()
contains
  logical function above(j)
    integer :: j
    above = x(j) > 2.0
  end function above
  integer function count_all()
    integer :: i
    count_all = 0
    do i = 1, n
       count_all = count_all + len_trim(name)
    end do
  end function count_all
end subroutine host

subroutine part2
  use tools
  real :: w(4)
  integer :: i
  do i = 1, 4
     w(i) = real(i)
  end do
  call scale(w, 4, 1.5)
  print *, w
  call host('abc', w, 4)
  print *, calls
  count = 0
  do i = 1, 3
     call tick
  end do
  print *, count, fact(5)
contains
  subroutine tick
    count = count + i
  end subroutine tick
  recursive integer function fact(k) result(r)
    integer :: k
    if (k <= 1) then
       r = 1
    else
       r = k * fact(k - 1)
    end if
  end function fact
end subroutine part2
