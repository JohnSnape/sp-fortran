c     misc.f - lower case, tab-format lines, implicit real*8, bounds,
c     character functions, integer*2, a second source file
	program misc
	implicit double precision (a-h, o-z)
	parameter (n = 5, title = 3.0d0)
	character*(*) greet
	parameter (greet = 'hello')
	dimension v(0:n), w(-2:2)
	integer*2 small
	integer huge
	logical flags(3)
	character*8 upper, s
	character*12 both
	common /flg/ flags, nflag
	external twice
c
	do 10 i = 0, n
	  v(i) = dble(i) / title
10	continue
	do 20 i = -2, 2
	  w(i) = i * i
20	continue
	write (6, 100) v, w
100	format (1x, 6f8.4 / 1x, 5f6.1)
	small = 32000
	small = small + 767
	write (6, 101) small, huge()
101	format (1x, 2i8)
	s = upper(greet)
	both = s // '!' // s(1:1)
	write (6, 102) s, both, len(both)
102	format (1x, a, ' | ', a, i4)
	call setflg
	write (6, 103) flags, nflag
103	format (1x, 3l2, i3)
	x = twice(2.5d0) + twice(twice(1.0d0))
	print 104, x
104	format (1x, 'twice: ', f6.2)
	print 105
105	format (1x, 'no list')
	end
c
	integer function huge()
	huge = 2**30 + (2**30 - 1)
	end
c
	character*8 function upper(t)
	character*(*) t
	upper = t
	do 10 i = 1, len(t)
	  k = ichar(t(i:i))
	  if (k .ge. 97 .and. k .le. 122) upper(i:i) = char(k - 32)
10	continue
	end
