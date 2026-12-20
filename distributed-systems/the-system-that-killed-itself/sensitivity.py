"""Follow-up specified after observing pre-pulse failures in the first 55 ms trial."""
import measure

design = measure.DESIGN
design["default"]["timeout"] = 120
design["cases"] = {name: case for name, case in design["cases"].items()
                   if name in ("steady", "retry", "rescue", "once", "bounded", "controlled", "breaker", "large")}
measure.main()
