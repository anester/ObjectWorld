---
id: ssh-logs
types: ssh.log, ssh.health
path: SSH hosts
keywords: ssh, log, journal, journalctl, tail, health, alerts, disk full, service failed
order: 351
---
# Host logs and health

Both take a `host`, an SSH host object.

**Host log** is a source for a log viewer's `source`: the journal of a `service`, or else a `file`
(a full path) followed as it grows. It starts with the last `tail` lines.

**Host health** looks every minute and raises alerts that clear when the problem goes away:

- pops up: the host can't be checked, a disk is `diskPercent` full, a service failed, or one of
  `services` isn't running;
- listed: memory is `memoryPercent` used, or the load over 5 minutes is more than twice the processors.

`color` is green, orange or red and `reasons` says why, for bindings.
