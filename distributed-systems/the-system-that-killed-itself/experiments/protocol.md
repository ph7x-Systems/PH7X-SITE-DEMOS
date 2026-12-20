# Decision rules fixed before capture

Three shuffled blocks. Keep every trial. Prime each pool with the same warm-up before the blocks.
Use individual requests for distributions, whole trials for variability. No significance tests.
Client time starts before the local gateway call and ends after the body is read.
Count a useful quote once when the gateway succeeds. Count late SQL separately, even after arrivals stop.
The retry case versus steady isolates the latency pulse. Once versus retry isolates the attempt limit.
Rescue changes two things at 5 s, skipping stale work on dequeue and suppressing further retries.
Compare the last second of admission with the first two. Define recovery as the start of the first
pair of consecutive whole seconds from second 3 with at least 81 successful arrivals each
(90 offered per second). Censor missing pairs. Also show the trajectory to detect relapse.
Call persistence consistent with feedback only if retry backlog grows after removal while steady
works and once drains. Four seconds of follow-up cannot establish indefinite failure.
Inspect submission lag and full drain. Never count drain as service recovery.
Closed clients replace each completed response immediately. Compare whole three-second runs.
Report nearest-rank percentiles. Treat sparse extremes as order statistics only.
