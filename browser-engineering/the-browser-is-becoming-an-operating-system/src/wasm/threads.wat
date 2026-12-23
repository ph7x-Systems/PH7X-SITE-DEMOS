;; WebAssembly threads: one module, instantiated in several workers over the
;; same shared memory. Compiled by tools/build-wasm.mjs into threads.wasm.
;;
;; Shared memory, imported, three i32 counters:
;;   0   the next chunk index to claim
;;   4   primes found so far, by every thread
;;   8   chunks finished, which the page reads for progress
;;
;; A shared memory can only be created by a cross-origin isolated page, so
;; this module cannot run on an ordinary page however the engine is built.
(module
  (import "env" "memory" (memory 1 1 shared))

  ;; The same trial division as count_primes in kernels.wat. A function cannot
  ;; be shared between two modules without linking them, so it is repeated.
  (func $count_primes (param $from i32) (param $to i32) (result i32)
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

  ;; work(chunk, limit) -> primes counted by this thread. Claims chunks with an
  ;; atomic add until none remain below `limit`, so a fast thread takes more.
  (func (export "work") (param $chunk i32) (param $limit i32) (result i32)
    (local $from i32) (local $to i32) (local $found i32) (local $mine i32)
    (block $exhausted
      (loop $claim
        (local.set $from
          (i32.mul (i32.atomic.rmw.add (i32.const 0) (i32.const 1)) (local.get $chunk)))
        (br_if $exhausted (i32.ge_u (local.get $from) (local.get $limit)))
        (local.set $to (i32.add (local.get $from) (local.get $chunk)))
        (if (i32.gt_u (local.get $to) (local.get $limit)) (then (local.set $to (local.get $limit))))
        (local.set $found (call $count_primes (local.get $from) (local.get $to)))
        (drop (i32.atomic.rmw.add (i32.const 4) (local.get $found)))
        (drop (i32.atomic.rmw.add (i32.const 8) (i32.const 1)))
        (local.set $mine (i32.add (local.get $mine) (local.get $found)))
        (br $claim)))
    (local.get $mine))
)
