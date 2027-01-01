# Validation: M/M/1

The tutorial *Simulation against Theory* (*SimuLean ▸ Tutorials*; *See it finished* opens its model) builds the textbook single-server queue, whose results can be checked
against queueing theory: Poisson arrivals (Source, exponential gaps, λ = 0.8 per minute) → a Queue → one
server (Multi-Server, capacity 1, exponential service, μ = 1 per minute) → Exit (a tally `time_in_system = age`). The
clock is in minutes. Its experiment runs 20 000 min with a warm-up of 2 000 min.

With ρ = λ/μ = 0.8, theory gives Wq = ρ/(μ − λ) = 4, Lq = ρ²/(1 − ρ) = 3.2, W = 1/(μ − λ) = 5, L = ρ/(1 − ρ) = 4.
Ten replications (seeds 1–10, 18 000 observed minutes each):

| Measure | Metric path | Simulated (mean ± 95 % half-width) | Theory |
|---|---|---|---|
| Wq — waiting time in the queue | `Queue.stay_avg` | 4.01 ± 0.22 | 4 |
| Lq — number in the queue | `Queue.content_avg` | 3.20 ± 0.18 | 3.2 |
| W — time in the system | `Exit.tally:time_in_system:mean` | 5.01 ± 0.22 | 5 |
| L — number in the system | derived `Lq + rho` | 4.00 ± 0.19 | 4 |
| ρ — server utilisation | `Server.utilization` | 0.801 ± 0.005 | 0.8 |

Every theoretical value is inside its interval. To repeat it through an agent:

```
simulean_run_headless horizon=20000 warmup=2000 replications=10 metrics=Wq=Queue.stay_avg;Lq=Queue.content_avg;W=Exit.tally:time_in_system:mean;rho=Server.utilization derived=L=Lq+rho
```

An EditMode test (`GuidedTourTests`) runs its finished model the same way (fewer replications) and checks the results against
the theory; the engine suites check an M/M/1 with ρ = 0.5 (`StandaloneTests/bugfixtests`).
