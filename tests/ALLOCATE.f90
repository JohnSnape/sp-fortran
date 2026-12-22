! Allocatable arrays: ALLOCATE, DEALLOCATE, STAT=, ALLOCATED, SIZE, LBOUND, UBOUND,
! allocatable dummy arguments, module allocatables, host association.
module store
  implicit none
  real, allocatable :: data(:)
  integer :: used = 0
contains
  subroutine init(n)
    integer :: n
    allocate(data(n))
    used = 0
  end subroutine init
  subroutine push(x)
    real :: x
    used = used + 1
    data(used) = x
  end subroutine push
  real function mean()
    integer :: i
    mean = 0
    do i = 1, used
       mean = mean + data(i)
    end do
    mean = mean / used
  end function mean
end module store


program alloctest
  call part1
  call part2
end program alloctest

subroutine part1
  implicit none
  integer, allocatable :: v(:)
  real, allocatable :: m(:,:)
  integer :: i, j, n, ierr
  n = 5
  print *, allocated(v)
  allocate(v(n))
  print *, allocated(v), size(v), lbound(v, 1), ubound(v, 1)
  do i = 1, n
     v(i) = i * i
  end do
  print *, v
  allocate(m(0:2, 3), stat=ierr)
  print *, ierr, size(m), size(m, 1), lbound(m, 1), ubound(m, 1), ubound(m, 2)
  do j = 1, 3
     do i = 0, 2
        m(i, j) = i + 10 * j
     end do
  end do
  print *, m(2, 3), m(0, 1)
  call total(v, n)
  call fill(v)
  print *, v
  deallocate(v)
  print *, allocated(v)
  allocate(v(2:4))
  do i = 2, 4
     v(i) = 0
  end do
  print *, size(v), lbound(v, 1)
  allocate(v(3), stat=ierr)
  print *, 'second allocate stat', ierr
  deallocate(v, m)
  deallocate(v, stat=ierr)
  print *, 'second deallocate stat', ierr
contains
  subroutine total(a, k)
    integer :: k, a(k)
    print *, 'sum', sum1(a, k)
  end subroutine total
  integer function sum1(a, k)
    integer :: k, a(k), i
    sum1 = 0
    do i = 1, k
       sum1 = sum1 + a(i)
    end do
  end function sum1
  subroutine fill(a)
    integer, allocatable :: a(:)
    integer :: i
    do i = lbound(a, 1), ubound(a, 1)
       a(i) = -a(i)
    end do
  end subroutine fill
end subroutine part1

subroutine part2
  use store
  implicit none
  integer, allocatable :: grid(:,:,:)
  double precision, allocatable :: w(:)
  integer :: i
  call init(4)
  call push(1.0)
  call push(2.0)
  call push(6.0)
  print *, mean(), size(data), used
  allocate(grid(2,3,4), w(0:1))
  grid(2,3,4) = 99
  grid(1,1,1) = 7
  print *, grid(2,3,4), grid(1,1,1), size(grid), ubound(grid, 3)
  w(0) = 0.5d0
  w(1) = w(0) * 3
  print *, w
  call inner
contains
  subroutine inner
    integer :: k
    do k = 1, 2
       grid(1, 1, k) = k
    end do
    print *, grid(1,1,1), grid(1,1,2), allocated(grid)
  end subroutine inner
end subroutine part2
