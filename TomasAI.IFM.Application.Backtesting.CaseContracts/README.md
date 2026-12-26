# Portable case contracts (W02a)

This standalone library references no IFM application or infrastructure assembly. It validates portable authored packages without opening databases, starting processes, resolving runtime services, or granting trading permission.

```csharp
using var accepted = await new PortableCasePackageLoader().LoadAsync(
    packageRoot, "case.json", contentStoreRoot, cancellationToken);
var resolved = new CasePackageResolver().Resolve(accepted);
```

Paths are canonical forward-slash paths relative to the package root. Content identifiers are `sha256:<64 lowercase hex characters>` and require an explicitly supplied content store containing files named by the hash. Neither environment variables nor a latest-version lookup can resolve missing inputs. Descriptors are recursively pinned, byte bounded, hash checked and schema checked. Known opaque codecs are accepted only as immutable authenticated byte payloads. Their semantic decoding and market coverage are not established here. The source format must equal the artifact's registered codec identifier.

Acceptance copies the authenticated bytes. File and JSON accessors return detached copies; subsequent file changes cannot alter the accepted snapshot. Windows acceptance authenticates the final opened handle location, rejects reparse points and device/traversal/alternate-stream names, and opens without write or delete sharing. Package limits bound individual bytes, total accepted bytes, graph depth and artifact count.

Resolution validates reference/baseline/registry identity, all declared dependency edges and cycles, feature membership, global source identity and assertion case identity. It replaces the complete baseline configuration; consumer activation selectors must match the reference. Overrides require a declared category, an existing exact JSON pointer, a reason and either the exact old typed value or its canonical hash. Arrays can only be replaced in full. Duplicate or overlapping targets are rejected. Complete affected documents are revalidated after replacement. The result includes stable input pins, field origins and differences.

Every result is **SchemaReady** with **CoverageValidated=false**. W02b must establish consumer activation predicates, adapter behavior, semantic source availability, financial command admissibility, assertion evidence bindings and runtime isolation before any execution admission. An opaque executable descriptor is an authenticated input, never permission to execute it. Synthetic or transformed material cannot be relabelled Recorded.
