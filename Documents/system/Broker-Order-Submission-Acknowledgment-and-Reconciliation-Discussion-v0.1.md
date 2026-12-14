# Broker order submission acknowledgment and reconciliation

**Date:** 13 December 2026  
**Status:** Recorded requirement for the later broker-order execution discussion; not an implemented contract  
**Scope:** Initial broker acknowledgment and resilient recovery. Detailed broker order/fill lifecycle design is deferred. The present work remains the single executing order-submission path.

## 1. Required definitive outcomes

The broker submission call must return a meaningful **broker-confirmed** receipt, not merely confirmation that our adapter queued a request or handed bytes to a client library.

There are exactly two definitive submission outcomes:

| Outcome | Required meaning |
| --- | --- |
| Submission succeeded | The broker acknowledged the identified order and accepted responsibility for processing it asynchronously. This confirms submission, not a fill or necessarily exchange acceptance |
| Submission failed | The broker/adapter provides a conclusive rejection/error proving that processing of this submission has not started. A positive acknowledgment followed later by rejection belongs to the subsequent order lifecycle; it cannot retrospectively become a failed initial submission |

A successful receipt must identify the submitted order and its acknowledgment. A failed receipt must identify the attempted submission and carry a reason/error with sufficient evidence to distinguish a proven refusal from a lost reply. Exact fields, acknowledgment source, adapter mappings and persistence placement will be specified during broker-order execution design.

The current `AcceptedForDispatch` name/behavior is not sufficient merely because it denotes local adapter acceptance. A future contract must prove the required broker acknowledgment boundary. Existing contracts and stored events must remain readable; migration/versioning is part of the later discussion. This note does not claim that the current implementation already provides the stronger live-broker guarantee.

## 2. Missing replies are unresolved knowledge, not a third broker outcome

Network loss, a timeout or a process crash can prevent us from receiving an acknowledgment even when the broker received the order. Such a condition cannot truthfully be reported as definitive submission failure or as proof that no processing started.

Model this as **awaiting acknowledgment/reconciliation**, an operational state of our knowledge, separate from the two definitive broker submission outcomes. Do not manufacture an accepted/rejected result to force completion, and do not automatically resubmit while the original outcome is unresolved. The submission caller may need a timeout/unresolved indication; its exact API representation is intentionally deferred rather than hidden as a false definitive receipt.

This distinction preserves the required two-outcome broker contract while recognizing that communication failure can temporarily prevent us from knowing which outcome occurred.

## 3. Event-sourced broker ownership and reconnect

The broker-order execution subsystem must provide event-sourced resiliency and fault tolerance for submission, acknowledgments, order status, executions and resulting positions. Known broker order identities and the associated submission context/status must be recoverable from our own stored history.

After failure/reconnect, contact the broker and reconcile its authoritative current order/status, executions and positions with the known broker orders/status/positions in our system. Resolve interrupted submissions and incorporate missing facts before trusting recovered exposure or resubmitting any order. Cover the crash between sending an order and persisting/receiving its acknowledgment; known-ID recovery alone must not overlook an order whose acknowledgment was lost.

The later design must specify the durable identity/intent boundary relative to external submission, broker discovery coverage, duplicate prevention, partial fills, reconnect sequencing, event replay and reconciliation acceptance tests. A memory buffer is not durable event sourcing. Broker-side durability must be distinguished from the intentionally volatile risk actor's pre-dispatch state. No particular SQL/fsync placement or provider guarantee is assumed here; this remains a required design decision.

## 4. Separation from the single submission actor

The [single-actor design](ES-Daily-Single-Actor-In-Memory-Execution-Design-v0.1.md) and [implementation plan](ES-Daily-Single-Actor-In-Memory-Execution-Implementation-Plan-v1.0.md) retain one executing submission owner, in-memory Portfolio/Fund authorization, drop-on-busy and one broker call for each approved submission intent.

The broker call is the boundary to the broker-order subsystem's acknowledgment responsibility. Once the initial outcome is finalized, subsequent asynchronous order processing and Portfolio/Fund lifecycle/accounting updates do not require the original risk invocation to orchestrate them. Current exposure must still be available as explicit prepared evidence for future authorizations.

Do not expand the present actor task into a full broker-lifecycle redesign. Carry this note forward as a required input when broker-order execution is discussed, and align the receipt contract before claiming live-broker submission qualification. No code, existing wire enums, service behavior or runtime activation changes are made by recording this requirement.
