# Third-party notices

SP Fortran's own code is MIT-licensed (see LICENSE). The run-time library's I/O is ported from
**libf2c**, the run-time library of netlib's f2c Fortran-to-C translator:

- `runtime/SpFortran.Runtime/Fmt.cs`: the FORMAT parser and interpreter (`fmt.c`), output edit
  descriptors (`wrtfmt.c`, `wref.c`, `fmtlib.c`), input edit descriptors (`rdfmt.c`)
- `runtime/SpFortran.Runtime/Io.cs`: sequential formatted and internal I/O (`sfe.c`, `wsfe.c`,
  `rsfe.c`, `iio.c`, `open.c`), list-directed output and input (`lwrite.c`, `lread.c`, `wsle.c`),
  the error messages (`err.c`)
- `runtime/SpFortran.Runtime/F.cs`: STOP and PAUSE (`s_stop.c`, `s_paus.c`), character
  assignment, concatenation and comparison (`s_copy.c`, `s_cat.c`, `s_cmp.c`, `i_indx.c`), the
  integer and real powers (`pow_ii.c`, `pow_ri.c`, `pow_di.c`, `pow_zi.c`), AMOD/MOD, SIGN, DIM,
  AINT, ANINT, NINT and the COMPLEX functions (`c_div.c`, `c_abs.c`/`cabs.c`, `c_sqrt.c`,
  `c_exp.c`, `c_log.c`, `c_sin.c`, `c_cos.c`)
- `compiler/SpFortran.Compiler`: `X**k` for a constant k is multiplied out in the same order as
  f2c's `putpower` (putpcc.c), so results round the same way

Their licence:

```
Copyright 1990 - 1997 by AT&T, Lucent Technologies and Bellcore.

Permission to use, copy, modify, and distribute this software
and its documentation for any purpose and without fee is hereby
granted, provided that the above copyright notice appear in all
copies and that both that the copyright notice and this
permission notice and warranty disclaimer appear in supporting
documentation, and that the names of AT&T, Bell Laboratories,
Lucent or Bellcore or any of their entities not be used in
advertising or publicity pertaining to distribution of the
software without specific, written prior permission.

AT&T, Lucent and Bellcore disclaim all warranties with regard to
this software, including all implied warranties of
merchantability and fitness.  In no event shall AT&T, Lucent or
Bellcore be liable for any special, indirect or consequential
damages or any damages whatsoever resulting from loss of use,
data or profits, whether in an action of contract, negligence or
other tortious action, arising out of or in connection with the
use or performance of this software.
```

f2c itself (the translator) is not part of SP Fortran. It is used only by the test tools, as the
reference that SP Fortran's output is compared with.
