;; Hand-written WebAssembly for the laboratories. Compiled by tools/build-wasm.mjs
;; into kernels.wasm. Every function mirrors a JavaScript function in
;; src/kernels/, loop for loop, so a comparison measures the runtime rather
;; than two different algorithms.
;;
;; Memory layout, decided by the caller (src/wasm/load.js):
;;   0 .. 24   the 25 weights of the 5 x 5 binomial kernel, row by row
;;             (1 4 6 4 1 times 1 4 6 4 1; data segment below)
;;   32 ..     buffers the caller places, 16-byte aligned
(module
  (memory (export "memory") 1)
  (data (i32.const 0)
    "\01\04\06\04\01" "\04\10\18\10\04" "\06\18\24\18\06" "\04\10\18\10\04" "\01\04\06\04\01")

  ;; count_primes(from, to) -> the number of primes in [from, to).
  ;; Mirrors countPrimes in src/kernels/primes.js.
  (func (export "count_primes") (param $from i32) (param $to i32) (result i32)
    (local $n i32) (local $d i32) (local $count i32)
    (local.set $n
      (select (i32.const 2) (local.get $from) (i32.lt_u (local.get $from) (i32.const 2))))
    (block $done
      (loop $next
        (br_if $done (i32.ge_u (local.get $n) (local.get $to)))
        (block $classified
          (if (i32.lt_u (local.get $n) (i32.const 4))
            (then
              (local.set $count (i32.add (local.get $count) (i32.const 1)))
              (br $classified)))
          (br_if $classified (i32.eqz (i32.and (local.get $n) (i32.const 1))))
          (local.set $d (i32.const 3))
          (block $prime
            (loop $divide
              (br_if $prime (i32.gt_u (i32.mul (local.get $d) (local.get $d)) (local.get $n)))
              (br_if $classified (i32.eqz (i32.rem_u (local.get $n) (local.get $d))))
              (local.set $d (i32.add (local.get $d) (i32.const 2)))
              (br $divide)))
          (local.set $count (i32.add (local.get $count) (i32.const 1))))
        (local.set $n (i32.add (local.get $n) (i32.const 1)))
        (br $next)))
    (local.get $count))

  ;; clamp(v, size) -> v - 2 limited to [0, size - 1]: the padded row or
  ;; column v reads source row or column clamp(v, size).
  (func $clamp (param $v i32) (param $size i32) (result i32)
    (if (result i32) (i32.lt_u (local.get $v) (i32.const 2))
      (then (i32.const 0))
      (else
        (if (result i32) (i32.ge_u (local.get $v) (i32.add (local.get $size) (i32.const 2)))
          (then (i32.sub (local.get $size) (i32.const 1)))
          (else (i32.sub (local.get $v) (i32.const 2)))))))

  ;; pad(src, dst, w, h): copy a w x h RGBA image into a (w + 4) x (h + 4)
  ;; buffer, replicating its edges. Mirrors padImage in src/kernels/image.js.
  (func (export "pad") (param $src i32) (param $dst i32) (param $w i32) (param $h i32)
    (local $x i32) (local $y i32) (local $sy i32) (local $pw i32) (local $ph i32)
    (local.set $pw (i32.add (local.get $w) (i32.const 4)))
    (local.set $ph (i32.add (local.get $h) (i32.const 4)))
    (loop $rows
      (local.set $sy (call $clamp (local.get $y) (local.get $h)))
      (local.set $x (i32.const 0))
      (loop $cols
        (i32.store
          (i32.add (local.get $dst)
            (i32.shl (i32.add (i32.mul (local.get $y) (local.get $pw)) (local.get $x)) (i32.const 2)))
          (i32.load
            (i32.add (local.get $src)
              (i32.shl
                (i32.add (i32.mul (local.get $sy) (local.get $w)) (call $clamp (local.get $x) (local.get $w)))
                (i32.const 2)))))
        (local.set $x (i32.add (local.get $x) (i32.const 1)))
        (br_if $cols (i32.lt_u (local.get $x) (local.get $pw))))
      (local.set $y (i32.add (local.get $y) (i32.const 1)))
      (br_if $rows (i32.lt_u (local.get $y) (local.get $ph)))))

  ;; blur_pixels(src, dst, w, y, x0, x1): blur output pixels [x0, x1) of row y,
  ;; one pixel at a time. Mirrors the loops of blurPadded in src/kernels/image.js:
  ;; a running pointer into the padded row and the 25 weights read in order.
  (func $blur_pixels (param $src i32) (param $dst i32) (param $w i32) (param $y i32)
                     (param $x0 i32) (param $x1 i32)
    (local $x i32) (local $stride i32) (local $base i32) (local $row i32) (local $p i32)
    (local $end i32) (local $k i32) (local $ky i32) (local $wt i32) (local $o i32)
    (local $s0 i32) (local $s1 i32) (local $s2 i32) (local $s3 i32)
    (local.set $stride (i32.shl (i32.add (local.get $w) (i32.const 4)) (i32.const 2)))
    (local.set $x (local.get $x0))
    (local.set $o
      (i32.add (local.get $dst) (i32.shl (i32.add (i32.mul (local.get $y) (local.get $w)) (local.get $x0)) (i32.const 2))))
    (local.set $base
      (i32.add (i32.add (local.get $src) (i32.mul (local.get $y) (local.get $stride))) (i32.shl (local.get $x0) (i32.const 2))))
    (block $done
      (loop $cols
        (br_if $done (i32.ge_u (local.get $x) (local.get $x1)))
        (local.set $s0 (i32.const 0))
        (local.set $s1 (i32.const 0))
        (local.set $s2 (i32.const 0))
        (local.set $s3 (i32.const 0))
        (local.set $k (i32.const 0))
        (local.set $ky (i32.const 0))
        (local.set $row (local.get $base))
        (loop $kys
          (local.set $p (local.get $row))
          (local.set $end (i32.add (local.get $row) (i32.const 20)))
          (loop $kxs
            (local.set $wt (i32.load8_u (local.get $k)))
            (local.set $s0 (i32.add (local.get $s0) (i32.mul (i32.load8_u (local.get $p)) (local.get $wt))))
            (local.set $s1 (i32.add (local.get $s1) (i32.mul (i32.load8_u offset=1 (local.get $p)) (local.get $wt))))
            (local.set $s2 (i32.add (local.get $s2) (i32.mul (i32.load8_u offset=2 (local.get $p)) (local.get $wt))))
            (local.set $s3 (i32.add (local.get $s3) (i32.mul (i32.load8_u offset=3 (local.get $p)) (local.get $wt))))
            (local.set $k (i32.add (local.get $k) (i32.const 1)))
            (local.set $p (i32.add (local.get $p) (i32.const 4)))
            (br_if $kxs (i32.lt_u (local.get $p) (local.get $end))))
          (local.set $row (i32.add (local.get $row) (local.get $stride)))
          (local.set $ky (i32.add (local.get $ky) (i32.const 1)))
          (br_if $kys (i32.lt_u (local.get $ky) (i32.const 5))))
        (i32.store8 (local.get $o) (i32.shr_u (i32.add (local.get $s0) (i32.const 128)) (i32.const 8)))
        (i32.store8 offset=1 (local.get $o) (i32.shr_u (i32.add (local.get $s1) (i32.const 128)) (i32.const 8)))
        (i32.store8 offset=2 (local.get $o) (i32.shr_u (i32.add (local.get $s2) (i32.const 128)) (i32.const 8)))
        (i32.store8 offset=3 (local.get $o) (i32.shr_u (i32.add (local.get $s3) (i32.const 128)) (i32.const 8)))
        (local.set $x (i32.add (local.get $x) (i32.const 1)))
        (local.set $o (i32.add (local.get $o) (i32.const 4)))
        (local.set $base (i32.add (local.get $base) (i32.const 4)))
        (br $cols))))

  ;; blur_scalar(src, dst, w, h): one blur pass, src padded by pad().
  (func (export "blur_scalar") (param $src i32) (param $dst i32) (param $w i32) (param $h i32)
    (local $y i32)
    (block $done
      (loop $rows
        (br_if $done (i32.ge_u (local.get $y) (local.get $h)))
        (call $blur_pixels (local.get $src) (local.get $dst) (local.get $w) (local.get $y)
          (i32.const 0) (local.get $w))
        (local.set $y (i32.add (local.get $y) (i32.const 1)))
        (br $rows))))

  ;; blur_simd(src, dst, w, h): the same pass, four pixels per iteration.
  ;; Sixteen bytes become two vectors of eight unsigned 16-bit lanes; every
  ;; lane accumulates weight x value, which never exceeds 65408, so the
  ;; wrapping 16-bit adds are exact. The last w mod 4 pixels of each row take
  ;; the scalar path.
  (func (export "blur_simd") (param $src i32) (param $dst i32) (param $w i32) (param $h i32)
    (local $x i32) (local $y i32) (local $ky i32) (local $k i32) (local $stride i32)
    (local $base i32) (local $row i32) (local $p i32) (local $end i32) (local $w4 i32)
    (local $v v128) (local $wv v128) (local $lo v128) (local $hi v128)
    (local.set $stride (i32.shl (i32.add (local.get $w) (i32.const 4)) (i32.const 2)))
    (local.set $w4 (i32.and (local.get $w) (i32.const -4)))
    (block $done
      (loop $rows
        (br_if $done (i32.ge_u (local.get $y) (local.get $h)))
        (local.set $x (i32.const 0))
        (local.set $base (i32.add (local.get $src) (i32.mul (local.get $y) (local.get $stride))))
        (block $vectors
          (loop $vec
            (br_if $vectors (i32.ge_u (local.get $x) (local.get $w4)))
            (local.set $lo (v128.const i32x4 0 0 0 0))
            (local.set $hi (v128.const i32x4 0 0 0 0))
            (local.set $k (i32.const 0))
            (local.set $ky (i32.const 0))
            (local.set $row (local.get $base))
            (loop $kys
              (local.set $p (local.get $row))
              (local.set $end (i32.add (local.get $row) (i32.const 20)))
              (loop $kxs
                (local.set $wv (i16x8.splat (i32.load8_u (local.get $k))))
                (local.set $v (v128.load (local.get $p)))
                (local.set $lo
                  (i16x8.add (local.get $lo) (i16x8.mul (i16x8.extend_low_i8x16_u (local.get $v)) (local.get $wv))))
                (local.set $hi
                  (i16x8.add (local.get $hi) (i16x8.mul (i16x8.extend_high_i8x16_u (local.get $v)) (local.get $wv))))
                (local.set $k (i32.add (local.get $k) (i32.const 1)))
                (local.set $p (i32.add (local.get $p) (i32.const 4)))
                (br_if $kxs (i32.lt_u (local.get $p) (local.get $end))))
              (local.set $row (i32.add (local.get $row) (local.get $stride)))
              (local.set $ky (i32.add (local.get $ky) (i32.const 1)))
              (br_if $kys (i32.lt_u (local.get $ky) (i32.const 5))))
            (v128.store
              (i32.add (local.get $dst)
                (i32.shl (i32.add (i32.mul (local.get $y) (local.get $w)) (local.get $x)) (i32.const 2)))
              (i8x16.narrow_i16x8_u
                (i16x8.shr_u
                  (i16x8.add (local.get $lo) (v128.const i16x8 128 128 128 128 128 128 128 128))
                  (i32.const 8))
                (i16x8.shr_u
                  (i16x8.add (local.get $hi) (v128.const i16x8 128 128 128 128 128 128 128 128))
                  (i32.const 8))))
            (local.set $x (i32.add (local.get $x) (i32.const 4)))
            (local.set $base (i32.add (local.get $base) (i32.const 16)))
            (br $vec)))
        (call $blur_pixels (local.get $src) (local.get $dst) (local.get $w) (local.get $y)
          (local.get $w4) (local.get $w))
        (local.set $y (i32.add (local.get $y) (i32.const 1)))
        (br $rows))))
)
