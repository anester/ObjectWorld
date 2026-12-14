# Spec 26: SSH hosts

**Status:** agreed 2026-12-14. Depends on Spec 17.
**Idea:** watch Linux servers and run your usual commands on them.

An extension, `objectworld.ssh`, running the installed OpenSSH `ssh`, so your own `~/.ssh/config`,
keys and agent apply. ObjectWorld never reads or stores keys or passwords. No new package.

| Task | State |
|---|---|
| 26.1 Host object and connection test | Not started |
| 26.2 Disk, memory, load and services | Not started |
| 26.3 Logs | Not started |
| 26.4 Saved commands and service restart | Not started |
| 26.5 Health and alerts | Not started |
| 26.6 Sample, help, checks | Not started |

## 1. Objects

| Object | What it is |
|---|---|
| **SSH host** | A name from your SSH config, or `user@host`. Read-only by default |
| **Host status** | Tables of disks, memory and load, and systemd services |
| **Host log** | A source for the log viewer: `journalctl` for a service, or a file followed |
| **Command** | A saved command with fields, shown in full before it runs |

## 2. Safety

- Connects only in a trusted world.
- Keys that need a password work through the SSH agent only; nothing prompts.
- An unknown host key is refused, and it says to connect once in a terminal.
- Field values are quoted for the remote shell, never pasted into the command text.

## 3. Changes

Saved commands and service restart, under the rules of Spec 19 §1. A saved command can do anything
your account can, so it counts as a change even when it only reads.

## 4. Not included

Password sign-in, an interactive terminal, file copying, and non-Linux hosts.
