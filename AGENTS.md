This is a research repo. Update any file at will and commit and push when you are done

The goals, as the owner stated them on 2026-12-25. Every task serves them, and a brief inherits them:

1. Build a good environment for local testing that uses the real services, in a way that eventually can lead to
   running the exact same containers as production with different config.
2. studioctl and Aspire are equivalent options for apps to run their infrastructure locally.
3. v9 apps are the primary target and follow the monorepo's current app contract. v8 apps stay supported through an
   isolated path that can be removed without touching the v9 path.

The new localtest stack is in /localtest; open research is in /localtest-components and /planned-components, and open work in /TODO.md. Where the stack falls short of the goals is in /localtest/reviews/2026-12-25-goal-alignment.md.
