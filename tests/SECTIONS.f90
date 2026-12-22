! Array sections: A(2:4), A(:,1), A(::2), A(5:1:-1) in expressions, assignments (also overlapping ones),
! PRINT and READ, SUM and the like, SIZE, sections of CHARACTER, derived-type and allocatable arrays,
! sections and array expressions passed to array arguments.
program sectiontest
  call part1
  call part2
end program sectiontest

subroutine part1
  implicit none
  integer :: a(10), m(3,4), i, j
  real :: x(5), y(5)
  character(len=2) :: c(4)
  do i = 1, 10
     a(i) = i
  end do
  print *, a(2:4)
  print *, a(8:), a(:3), a(::3), a(10:1:-4)
  a(2:4) = 0
  print *, a
  a(1:5) = a(6:10)
  print *, a
  a(2:10) = a(1:9)
  print *, a
  do j = 1, 4
     do i = 1, 3
        m(i, j) = 10 * i + j
     end do
  end do
  print *, m(:, 2)
  print *, m(2, :)
  print *, m(2:3, 2:3)
  m(:, 4) = [100, 200, 300]
  m(1, :) = m(1, :) + 1
  print *, m
  print *, sum(m(2, :)), maxval(m(:, 1)), sum(a(2:4) * 2)
  x = [1.0, 2.0, 3.0, 4.0, 5.0]
  y = 0
  y(2:4) = x(1:3) + x(3:5)
  print *, y
  c(1) = 'ab'
  c(2) = 'cd'
  c(3:4) = c(1:2)
  print *, c
  call twice(a(3:6), 4)
  call twice(m(:, 2), 3)
  print *, a, m(:, 2)
  call show(x * 2, 5)
  call show([7.0, 8.0], 2)
end subroutine part1

subroutine part2
  implicit none
  type pt
     real :: v
  end type
  type(pt) :: p(4), q(4)
  real, allocatable :: w(:,:)
  integer :: k(6)
  character(len=8) :: s
  integer :: i
  do i = 1, 4
     p(i)%v = i
  end do
  q(2:3) = p(1:2)
  q(1) = p(4)
  q(4)%v = 0
  print *, q(1)%v, q(2)%v, q(3)%v, q(4)%v
  p(2:4) = p(1:3)
  print *, p(1)%v, p(2)%v, p(3)%v, p(4)%v
  allocate(w(3,2))
  w = 1.5
  w(2:3, 2) = [4.0, 5.0]
  w(1, :) = 9
  print *, w
  print *, sum(w(:, 2)), size(w(2:3, :))
  read *, k(2:4)
  print *, k
  s = 'abcdefgh'
  print *, s(3:5), s(:2), s(7:)
  s(2:3) = 'ZZ'
  print *, s
end subroutine part2

subroutine twice(v, n)
  integer :: n, v(n), i
  do i = 1, n
     v(i) = v(i) * 2
  end do
end subroutine twice
subroutine show(v, n)
  integer :: n
  real :: v(n)
  print *, v
end subroutine show
