# Offline archive window protocol

This additive capability belongs only to the standalone Backtesting replay host.
The provider/native library, application ACK/clock semantics and existing frozen
executables are unchanged.

The `Create` reply advertises `ArchiveWindowVersion: 1`. Managed callers must
require this capability before requesting a window; an older executable must not
silently receive an unsupported window request.

An `Open` payload may omit all five fields, retaining the original unbounded
reader behavior, or supply all five:

```json
{
  "FromAvailableNs": 1793747100000000000,
  "ToAvailableNsExclusive": 1793747105000000000,
  "ExpectedInstrument": 42,
  "ExpectedPublisher": 1,
  "ExpectedSchema": 2
}
```

Bounds are positive signed 64-bit UTC nanoseconds with `from < to`.
Instrument is a nonzero unsigned 32-bit ID; publisher is a nonzero unsigned
16-bit ID; schema is trades (`4`), MBP-1 (`1`) or MBP-10 (`2`). Missing, null, wrong-type, overflowing
or invalid fields fail closed whenever any window field is present.

Selection uses the shared decoder's **normalized monotonic causal availability**,
not an independent comparison against event or receive time. The prefix is
decoded and validated locally to preserve the availability clamp and original
global DBN ordinal (including mapping/system records). Every normalized price
record's instrument/publisher/schema is checked before discard, including the
first excluded suffix record. Frames with `from <= available < to` retain all
original fields and are sent in original order. The first `available >= to`
ends this reader successfully through a private callback sentinel. Other decode,
mapping, I/O, cancellation and channel failures remain failures.

Trades-only files emit trade presence without a synthetic quote; MBP files emit
their actual top level and a trade only for a source trade action. Window schema
must match each normalized record. Existing MBP-10-only decoder entry points
remain strict; the standalone host's file reader accepts the three explicit schemas.

Full-file length/SHA-256 checks and metadata dataset/schema validation remain
required. Windowing does not claim to validate unconsumed records beyond the
first excluded suffix record, consistent with ending the former managed reader
at that point. It does not replace the necessary selected warmup prefix with a
single quote, renumber records, initialize a book, apply future state, create
trades or fabricate fills. The managed caller remains responsible for freezing
the correct warmup/business source ranges and applying every admitted record.
