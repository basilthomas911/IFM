# SDK memory and constructor component probe

Run each scenario in a fresh process. Exact executed Core, JetStream, MessagingInfraV3 and CaseSupervision DLL hashes are checked before fixture effects. No server or socket connection starts.

Scenarios cover preallocation Copy/UTF8 rejection, escaped Messaging array retention through dequeue/GC, actual Core/JS constructor channel options, null-owner defaults/custom pools, sealed owner admission versus established cleanup, immediate hard deadlines without timer ticks, and throwing finalizer callbacks. Logical subscriptions retire on disposal; raw byte credits remain while actual aliases are reachable.

Evidence is source/component only, with SupervisionReady=false. It does not qualify network pressure, normal startup, durable broker recovery, strategy behavior or financial lifecycles. Negative tests deliberately latch faults; old failure receipts stay immutable.
