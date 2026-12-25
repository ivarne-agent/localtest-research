This is a research repo. Update any file at will and commit and push when you are done

The goals, as the owner stated them on 2026-12-25. Every task serves them, and a brief inherits them:

1. Build a good environment for local testing that uses the real services, in a way that eventually can lead to
   running the exact same containers as production with different config.
2. studioctl and Aspire are equivalent options for apps to run their infrastructure locally.
3. The runtime is the same for v8 and v9 apps. Compatibility code that exists only for v8 apps to work is clearly
   marked as such, so it can be found and removed later.
4. The stack can run with every service in Production as well as in Development. Nothing that must be configured for
   localtest depends on the environment name. Getting there takes a lot of upstream work; every local modification
   keeps it in mind, so a local setting is its own explicit setting and never a side effect of `Development`.
5. Free ports are used where possible. A fixed port on the developer's machine is often a problem, because it
   clashes with what already runs there; a host port is fixed only when something outside the stack has to know it in
   advance, and then it can be changed.

The new localtest stack is in /localtest; open research is in /localtest-components and /planned-components, and open work in /TODO.md. Where the stack falls short of the goals is in /localtest/reviews/2026-12-25-goal-alignment.md.
