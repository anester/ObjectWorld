---
id: ssh-host
types: ssh.host, ssh.status
path: SSH hosts
keywords: ssh, linux, server, host, disk, memory, load, services, systemd
order: 350
---
# SSH hosts

An **SSH host** is a name from your SSH config, or `user@host`. ObjectWorld runs your installed OpenSSH
`ssh`, so your own config, keys and agent apply; it never reads or stores keys or passwords.

- It connects only in a trusted world.
- Nothing prompts: a key with a password works through the SSH agent only.
- An unknown host key is refused. Connect once in a terminal and check it.
- `readOnly` is on by default; while on, no saved command runs and no service is restarted.

**Test connection** says what runs on the host.

**Host status** is a source for a data grid. Set its `host` to an SSH host object, and `kind` to `disks`,
`memory` (with the load) or `services` (systemd). It looks again every `intervalSeconds`. The host must
run Linux.
