# Localtest component research

Research files for the question: *Localtest lags behind the platform components it emulates. Could it
instead use a subtree merge of the real components, and which component would be easiest to replace with
a container started by `studioctl env up`?*

Every service has since been vendored and runs in the new stack; the current truth is
[`../localtest/README.md`](../localtest/README.md), the component READMEs under
[`../localtest/components/`](../localtest/components/) and, for the changes to push upstream,
[`../localtest/upstreaming/`](../localtest/upstreaming/README.md). What remains here is the part still open.

## Files

| File | Content |
| --- | --- |
| `inspection-gui.md` | Design of the GUI where testers see everything the platform sent (deferred, task 8) |
