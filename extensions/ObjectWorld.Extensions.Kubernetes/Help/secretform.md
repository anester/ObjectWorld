---
id: secretform
types: k8s.secretform
path: Kubernetes
keywords: kubernetes, secret, password, token, keys, masked, form
order: 305
---
# Secret form

Creates or changes a Kubernetes secret. Enter the namespace and name, then keys and values; values are
masked, and can instead be taken from ObjectWorld's secret store. **Load keys** lists an existing
secret's keys: leave a value empty to keep it, remove a row to remove the key. **Preview** shows which
keys would be added, changed or removed; **Save** asks first.

Nothing you type is saved in the world or logged. The cluster's `readOnly` must be off.
