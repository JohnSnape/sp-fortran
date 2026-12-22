! Free-form source: ! comments, & continuation, ; separators, labels, names on loops,
! bare DO, EXIT and CYCLE, SELECT CASE, ::-declarations, TRIM, /= and friends.
program freeform
  implicit none
  integer :: i, n, total
  real :: x(5)
  character(len=20) :: msg
  total = 0
  n = 5
  do i = 1, n
     total = total + i * i   ! sum of squares
  end do
  print *, 'total =', total
  msg = 'a long string &
        &continued'
  print *, trim(msg)
  x(2) = 2.5; print *, x(2)
  if (total > 50 .and. n /= 4) then
     print *, 'big'
  else if (total == 0) then
     print *, 'zero'
  end if
  call greet('world')
  print *, twice(21)
10 continue
  do i = 1, 3
     if (i == 2) cycle
     if (i == 3) exit
     print *, 'i =', i
  end do
  select case (n)
  case (1:3)
     print *, 'small'
  case (4, 5)
     print *, 'medium'
  case default
     print *, 'large'
  end select
  call part2
end program freeform

subroutine greet(name)
  character(len=*), intent(in) :: name
  print '(2a)', 'hello ', name
end subroutine greet

integer function twice(k)
  integer, intent(in) :: k
  twice = 2 * &
       k
end function twice

subroutine part2
  implicit none
  integer :: i, j, k, found
  character(len=5) :: word
  logical :: flag
  outer: do i = 1, 5
     inner: do j = 1, 5
        if (j > i) cycle outer
        if (i * j > 8) exit outer
        k = i * j
     end do inner
  end do outer
  print *, 'stopped at', i, j, k
  k = 0
  do
     k = k + 1
     if (k >= 4) exit
  end do
  print *, 'k =', k
  word = 'two'
  select case (word)
  case ('one')
     print *, 1
  case ('two', 'three')
     print *, 'two or three'
  case default
     print *, 'other'
  end select
  flag = .true.
  select case (flag)
  case (.true.)
     print *, 'yes'
  case (.false.)
     print *, 'no'
  end select
  do i = 1, 12, 5
     select case (i)
     case (:3)
        print *, i, 'low'
     case (4:8)
        print *, i, 'mid'
     case (9:)
        print *, i, 'high'
     end select
  end do
  i = 3; j = 4; print *, i + j
  found = 0
  do 20 i = 1, 3
     found = found + i
20 continue
  print 30, found
30 format('found ', i3, ' !not a comment')
  print *, 'it''s ! text', "say ""hi"""
  if (found == 6) then ! comment after then
     print *, &
        'six', &
        found
  end if
end subroutine part2
