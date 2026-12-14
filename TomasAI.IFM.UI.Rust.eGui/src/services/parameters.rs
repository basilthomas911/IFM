//! Native typed parameter service. Initializer templates are generated from the
//! compiled public C# contracts; they contain no environment data or business
//! rules. Read pagination and writes share the caller's absolute deadline.
use crate::backend::{codec, contracts::*, schema::Registry, transport::Backend};
use rmpv::Value;
use std::collections::BTreeMap;
pub const ROOT: &str = "TomasAI.IFM.Domain.Reference.Shared.ParameterSets";

pub(super) const ORDER_CANDIDATE: &str = "TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition.PortfolioOrderCandidate";

// Only the explicitly versioned nullable tail may be absent. The complete
// 0..34 prefix remains mandatory; reading never pads or rewrites saved wire.
pub(super) fn absent_candidate_tail(kind: &str, name: &str, index: usize, length: usize) -> bool {
    kind == ORDER_CANDIDATE && (35..=index).contains(&length)
        && matches!((name, index), ("AssignedFundId", 35) | ("FuturesStopRisk", 36) | ("FuturesFunding", 37))
}

pub(super) fn validate_candidate_wire(kind: &str, wire: &Value) -> Result<(), String> {
    if kind == ORDER_CANDIDATE && !wire.as_array().is_some_and(|slots| (35..=38).contains(&slots.len())) {
        return Err("Incomplete or unreviewed candidate wire layout".into());
    }
    Ok(())
}


/// Provides kind for the parameters implementation.
pub fn kind(name: &str) -> String {
    format!("{ROOT}.{name}")
}


/// Convert named UI documents back into the typed backend model, accepting the
/// numeric enum representation emitted by the unchanged hybrid bridge.
pub fn from_document(
    registry: &Registry,
    kind: &str,
    json: &serde_json::Value,
) -> Result<Value, String> {
    if json.is_null() {
        return Ok(Value::Nil);
    }
    let kind = kind
        .strip_prefix("System.Nullable`1[")
        .filter(|_| !kind.ends_with("[]"))
        .and_then(|v| v.strip_suffix(']'))
        .unwrap_or(kind);
    if let Some(inner) = kind.strip_suffix("[]").or_else(|| {
        kind.strip_prefix("System.Collections.Immutable.ImmutableArray`1[")
            .and_then(|v| v.strip_suffix(']'))
    }) {
        return json
            .as_array()
            .filter(|v| v.len() <= 100_000)
            .ok_or("Invalid parameter document array")?
            .iter()
            .map(|v| from_document(registry, inner, v))
            .collect::<Result<Vec<_>, _>>()
            .map(Value::Array);
    }
    if let Ok(shape) = registry.describe(kind) {
        if shape.is_enum {
            return if let Some(n) = json.as_i64() {
                i32::try_from(n)
                    .map(Value::from)
                    .map_err(|_| "Parameter enum overflow".into())
            } else {
                registry.value_from_json(kind, json)
            };
        }
        if !shape.unions.is_empty() {
            return Err("Select a concrete parameter document type".into());
        }
        let fields = json
            .as_object()
            .ok_or("Expected parameter document object")?
            .iter()
            .map(|(name, value)| {
                let member = shape
                    .members
                    .iter()
                    .find(|(n, _, _)| n == name)
                    .ok_or_else(|| format!("Unrecognized parameter property {name}"))?;
                Ok((name.clone(), from_document(registry, &member.2, value)?))
            })
            .collect::<Result<BTreeMap<_, _>, String>>()?;
        let mut encoded = registry.encode(kind, &fields)?;
        // Match PortfolioOrderCandidateFormatter for newly constructed requests.
        // AssignedFundId remains an explicit nullable slot in new candidates.
        if kind == ORDER_CANDIDATE {
            let Value::Array(slots) = &mut encoded else { return Err("Invalid candidate encoding".into()); };
            if slots.len() != 38 { return Err("Unreviewed candidate schema".into()); }
            let length = if !slots[37].is_nil() { 38 } else if !slots[36].is_nil() { 37 } else { 36 };
            slots.truncate(length);
        }
        return Ok(encoded);
    }
    registry.value_from_json(kind, json)
}


/// Provides document for the parameters implementation.
pub fn document(
    registry: &Registry,
    kind: &str,
    wire: &Value,
    enums: bool,
) -> Result<serde_json::Value, String> {
    use serde_json::{Value as Json, json};
    if wire.is_nil() {
        return Ok(Json::Null);
    }
    validate_candidate_wire(kind,wire)?;
    let kind = kind
        .strip_prefix("System.Nullable`1[")
        .filter(|_| !kind.ends_with("[]"))
        .and_then(|v| v.strip_suffix(']'))
        .unwrap_or(kind);
    if let Some(inner) = kind.strip_suffix("[]").or_else(|| {
        kind.strip_prefix("System.Collections.Immutable.ImmutableArray`1[")
            .and_then(|v| v.strip_suffix(']'))
    }) {
        return wire
            .as_array()
            .ok_or("Invalid parameter document array")?
            .iter()
            .map(|v| document(registry, inner, v, enums))
            .collect::<Result<Vec<_>, _>>()
            .map(Json::Array);
    }
    if let Ok(shape) = registry.describe(kind) {
        if shape.is_enum {
            return if enums {
                registry.project(kind, wire)
            } else {
                Ok(json!(wire.as_i64().ok_or("Invalid parameter enum")?))
            };
        }
        if !shape.unions.is_empty() {
            let parts = wire
                .as_array()
                .filter(|v| v.len() == 2)
                .ok_or("Invalid parameter document union")?;
            let tag = parts[0].as_i64().ok_or("Invalid parameter document tag")?;
            let target = shape
                .unions
                .iter()
                .find(|(t, _)| *t == tag)
                .ok_or("Unknown parameter document tag")?;
            return document(registry, &target.1, &parts[1], enums);
        }
        let slots = wire.as_array().ok_or("Invalid parameter document model")?;
        let mut json = serde_json::Map::new();
        let original_draft_revision = Value::from(0);
        let absent_futures_watermark = Value::Nil;
        let original_trail_tightened = Value::from(false);
        for (name, index, inner) in shape.members {
            let slot = slots.get(index).or_else(|| {
                // Older retained order receipts predate the Fund draft revision.
                (kind == "TomasAI.IFM.Domain.Portfolio.Shared.Contracts.FundTradeSetupReference"
                    && name == "DraftRevision" && slots.len() == index)
                    .then_some(&original_draft_revision)
            }).or_else(|| {
                // Saved futures plans may predate the appended nullable trailing watermark.
                (kind == "TomasAI.IFM.Domain.Trade.Shared.Trade.Position.Plan.StrategyTradePlanSnapshot"
                    && matches!((name.as_str(), index), ("FuturesTrailingExtremePrice", 20) | ("FuturesStopPrice", 21))
                    && slots.len() >= 20 && slots.len() <= index)
                    .then_some(&absent_futures_watermark)
            }).or_else(|| {
                (kind == "TomasAI.IFM.Domain.Trade.Shared.Trade.Position.Plan.StrategyTradePlanSnapshot"
                    && name == "FuturesTrailTightened" && index == 22 && (20..=22).contains(&slots.len()))
                    .then_some(&original_trail_tightened)
            }).or_else(|| {
                // Legacy position snapshots have the complete 0..25 prefix; these
                // appended optional facts must stay absent rather than being invented.
                (kind == "TomasAI.IFM.Domain.Trade.Shared.StrategyPositionSnapshot"
                    && matches!((name.as_str(), index), ("DailyFuturesEntry", 26) | ("EndOfDayClosingQuotes", 27)
                        | ("MorningMonitoring", 28) | ("EsDailyMonitoring", 29))
                    && slots.len() >= 26 && slots.len() <= index)
                    .then_some(&absent_futures_watermark)
            }).or_else(|| {
                (kind == "TomasAI.IFM.Domain.Trade.Shared.DailyFuturesEntryState"
                    && name == "LifecycleVersion" && index == 9 && slots.len() == 9)
                    .then_some(&original_draft_revision)
            }).or_else(|| {
                // Match the published C# formatter's retained 9/12/13-slot shapes.
                (kind == "TomasAI.IFM.Domain.Trade.Shared.DailyFuturesEntryState"
                    && matches!(slots.len(), 9 | 12 | 13) && slots.len() <= index
                    && matches!((name.as_str(), index), ("OpeningWorkflowId", 10)
                        | ("OpeningDcTriggerId", 11) | ("Morning", 12) | ("EsDaily", 13)))
                    .then_some(&absent_futures_watermark)
            }).or_else(|| {
                (kind == "TomasAI.IFM.Domain.Trade.Shared.EstablishedTradeDefinition"
                    && name == "DailyFuturesEntry" && index == 18 && slots.len() == 18)
                    .then_some(&absent_futures_watermark)
            }).or_else(|| {
                // A candidate written before assignment was appended has the
                // complete 0..34 prefix. Its missing nullable tail is unassigned.
                absent_candidate_tail(kind, &name, index, slots.len())
                    .then_some(&absent_futures_watermark)
            }).ok_or_else(|| format!("Missing parameter document slot {kind}.{name}"))?;
            json.insert(
                name,
                document(registry, &inner, slot, enums)?,
            );
        }
        if kind == self::kind("ParameterValidationReport") {
            let issues = wire
                .as_array()
                .and_then(|v| v.get(1))
                .and_then(Value::as_array)
                .ok_or("Invalid validation issues")?;
            let valid = issues.iter().all(|v| {
                registry
                    .field(&self::kind("ParameterValidationIssue"), "Severity", v)
                    .is_ok_and(|v| v.as_str() != Some("Error"))
            });
            json.insert("IsValid".into(), Json::Bool(valid));
        }
        return Ok(Json::Object(json));
    }
    match kind {
        "System.DateTimeOffset" => Ok(json!(reference_offset(wire)?)),
        "System.DateTime" => Ok(json!(utc_roundtrip(timestamp(wire)?))),
        "System.TimeSpan" => Ok(json!(crate::services::parameter_fields::timespan(
            wire.as_i64().ok_or("Invalid duration")?
        ))),
        _ => registry.project(kind, wire),
    }
}


/// Provides overlay for the parameters implementation.
pub fn overlay(
    registry: &Registry,
    name: &str,
    original: &Value,
    fields: &BTreeMap<String, Value>,
) -> Result<Value, String> {
    overlay_type(registry, &kind(name), original, fields)
}


/// Provides overlay type for the parameters implementation.
pub fn overlay_type(
    registry: &Registry,
    kind: &str,
    original: &Value,
    fields: &BTreeMap<String, Value>,
) -> Result<Value, String> {
    let shape = registry.describe(kind)?;
    let mut copy = original.clone();
    let Value::Array(ref mut slots) = copy else {
        return Err("Invalid parameter request template".into());
    };
    for (key, value) in fields {
        let (_, index, _) = shape
            .members
            .iter()
            .find(|(n, _, _)| n == key)
            .ok_or_else(|| format!("Unknown parameter request field {key}"))?;
        let slot = slots
            .get_mut(*index)
            .ok_or("Incomplete parameter request template")?;
        *slot = value.clone();
    }
    Ok(copy)
}


/// Provides template for the parameters implementation.
pub fn template(name: &str) -> Result<Value, String> {
    // Generated data is compiled into the executable, never read from an external
    // script/configuration at runtime. Unknown requests cannot gain a route.
    let values: BTreeMap<String, Vec<u8>> = serde_json::from_str(include_str!(
        "../../tests/fixtures/backend/parameter-request-defaults.json"
    ))
    .map_err(|e| e.to_string())?;
    codec::decode(values.get(name).ok_or("Unsupported parameter request")?)
}


/// Provides query for the parameters implementation.
pub async fn query(
    backend: &Backend,
    registry: &Registry,
    name: &str,
    mut fields: BTreeMap<String, Value>,
    deadline: tokio::time::Instant,
) -> Result<Value, String> {
    let (actor, verb) = registry.route(&kind(name))?;
    if !matches!(actor, "ParameterSetQuery" | "ParameterAssignmentQuery" | "ParameterStartupQuery" | "ParameterPreparationQuery") {
        return Err("Not a parameter query".into());
    }
    let subject = ActorSubject::query(actor, verb, "none");
    fields.insert("Subject".into(), subject.wire());
    let body = overlay(registry, name, &template(name)?, &fields)?;
    let reply = backend
        .request_until(&subject, &body, deadline, None)
        .await?;
    Ok(service_result(&reply)?.clone())
}


/// Provides versions for the parameters implementation.
pub async fn versions(
    backend: &Backend,
    registry: &Registry,
    component: &str,
    set: Option<uuid::Uuid>,
    deadline: tokio::time::Instant,
) -> Result<Vec<Value>, String> {
    let mut fields = BTreeMap::from([
        ("ComponentCode".into(), component.into()),
        ("SetId".into(), set.unwrap_or_default().to_string().into()),
    ]);
    let mut all = vec![];
    let mut cursor = None;
    let mut identities = std::collections::BTreeSet::new();
    for _ in 0..100 {
        let wire = query(
            backend,
            registry,
            "ListParameterVersionsQuery",
            fields.clone(),
            deadline,
        )
        .await?;
        let rows = wire
            .as_array()
            .filter(|v| v.len() <= 100)
            .ok_or("Invalid parameter version page")?;
        for wire in rows {
            let row = registry.project(&kind("ParameterSetVersion"), wire)?;
            if row["Reference"]["ComponentCode"] != component {
                return Err("Parameter page crossed selected component".into());
            }
            let id = row["Reference"]["SetId"]
                .as_str()
                .ok_or("Missing parameter set identity")?;
            if set.is_some_and(|v| v.to_string() != id) {
                return Err("Parameter page crossed set identity".into());
            }
            let version = row["Reference"]["Version"]
                .as_i64()
                .filter(|v| *v > 0)
                .ok_or("Invalid parameter version")?;
            if !identities.insert((id.to_string(), version)) {
                return Err("Duplicate parameter version or nonadvancing page".into());
            }
            all.push(wire.clone());
        }
        if rows.len() < 100 {
            return Ok(all);
        }
        let last = registry.project(&kind("ParameterSetVersion"), rows.last().unwrap())?;
        let name = last["Name"].as_str().ok_or("Missing parameter name")?;
        let id = last["Reference"]["SetId"]
            .as_str()
            .ok_or("Missing parameter identity")?;
        let version = last["Reference"]["Version"]
            .as_i64()
            .ok_or("Missing parameter version")?;
        let next = (name.to_string(), id.to_string(), version);
        if cursor.as_ref() == Some(&next) {
            return Err("Parameter page cursor did not advance".into());
        }
        cursor = Some(next);
        fields.insert("AfterName".into(), name.into());
        fields.insert("AfterSetId".into(), id.into());
        fields.insert("AfterVersion".into(), version.into());
    }
    Err("Parameter listing exceeds 10000 versions; select a specific set".into())
}


/// Provides command for the parameters implementation.
pub async fn command(
    backend: &Backend,
    registry: &Registry,
    name: &str,
    entity: uuid::Uuid,
    request: uuid::Uuid,
    mut fields: BTreeMap<String, Value>,
    deadline: tokio::time::Instant,
) -> Result<(), String> {
    let (actor, verb) = registry.route(&kind(name))?;
    if !matches!(actor, "ParameterSetCommand" | "ParameterAssignmentCommand") {
        return Err("Unsupported parameter mutation actor".into());
    }
    let subject = ActorSubject {
        kind: ActorKind::Command,
        name: actor.into(),
        verb: verb.into(),
        entity: entity.simple().to_string(),
    };
    if entity.is_nil() || request.is_nil() {
        return Err("Missing parameter command identity".into());
    }
    fields.insert("Subject".into(), subject.wire());
    fields.insert(
        "EntityId".into(),
        Value::Array(vec![entity.to_string().into()]),
    );
    fields.insert("CommandId".into(), request.to_string().into());
    let body = overlay(registry, name, &template(name)?, &fields)?;
    let preparation_slot = match name {
        "AssignParameterVersionCommand" => Some(0),
        "RetireParameterVersionCommand" => Some(1),
        "PublishParameterVersionCommand" => Some(2),
        "CreateParameterSetCommand" if !registry.wire_field(&kind(name), "LegacySource", &body)?.is_nil() => Some(4),
        _ => None,
    };
    let mut reply = Value::Nil;
    for attempt in 0..3 {
        let prepared = if let Some(slot) = preparation_slot {
            let mut preparation = vec![Value::Nil; 5];
            preparation[slot] = body.clone();
            let evidence_subject = ActorSubject::query("ParameterPreparationQuery", "GetParameterCommandEvidence", "none");
            let evidence_request = overlay(registry, "PrepareParameterCommandQuery",
                &template("PrepareParameterCommandQuery")?, &BTreeMap::from([
                    ("Subject".into(), evidence_subject.wire()),
                    ("Preparation".into(), Value::Array(preparation)),
                ]))?;
            let result = match backend.request_until(&evidence_subject, &evidence_request, deadline, None)
                .await.and_then(|reply| service_result(&reply).cloned()) {
                Ok(result) => result,
                Err(error) if attempt < 2 && (error.contains("PARAM.EVIDENCE_STALE")
                    || error.contains("PARAM.PROJECTION_LAG")) =>
                {
                    let retry_at = tokio::time::Instant::now()
                        + std::time::Duration::from_millis(100 * (attempt + 1));
                    if retry_at >= deadline {
                        return Err(error);
                    }
                    tokio::time::sleep_until(retry_at).await;
                    continue;
                }
                Err(error) => return Err(error),
            };
            let evidence = result.as_array().filter(|values| values.len() == 2)
                .ok_or("Invalid parameter evidence response")?;
            let returned_operation = evidence[0].as_str().and_then(|id| uuid::Uuid::parse_str(id).ok());
            if returned_operation != Some(request) {
                return Err("Parameter preparation changed command intent".into());
            }
            let candidate = overlay(registry, name, &body, &BTreeMap::from([("Evidence".into(), evidence[1].clone())]))?;
            validate_prepared_command(registry, name, &body, &candidate)?;
            candidate
        } else {
            body.clone()
        };
        reply = backend.request_until(&subject, &prepared, deadline, None).await
            .map_err(|error| format!("OutcomeUnknown: {error}"))?;
        let stale = service_result(&reply).is_err_and(|error| error.contains("PARAM.EVIDENCE_STALE"));
        if !stale || preparation_slot.is_none() || attempt == 2 {
            break;
        }
    }
    match service_result(&reply) {
        Ok(v)
            if v.as_array()
                .and_then(|v| v.first())
                .and_then(Value::as_str)
                .is_some_and(|s| uuid::Uuid::parse_str(s).is_ok_and(|value| value == request)) =>
        {
            Ok(())
        }
        Ok(_) => Err("OutcomeUnknown: malformed parameter acknowledgement".into()),
        Err(error)
            if reply
                .as_array()
                .and_then(|v| v.first())
                .and_then(Value::as_bool)
                == Some(false) =>
        {
            Err(error)
        }
        Err(error) => Err(format!("OutcomeUnknown: {error}")),
    }
}


/// Checks that preparation adds evidence without changing the requested business intent.
fn validate_prepared_command(
    registry: &Registry,
    name: &str,
    original: &Value,
    prepared: &Value,
) -> Result<(), String> {
    let shape = registry.describe(&kind(name))?;
    let evidence = shape.members.iter().find(|(name, _, _)| name == "Evidence")
        .map(|(_, index, _)| *index).ok_or("Missing parameter evidence contract")?;
    let original = original.as_array().ok_or("Invalid parameter command")?;
    let prepared = prepared.as_array().ok_or("Invalid prepared parameter command")?;
    if original.len() != prepared.len() || prepared.get(evidence).is_none_or(Value::is_nil)
        || original.iter().zip(prepared).enumerate().any(|(index, (before, after))| index != evidence && before != after)
    {
        return Err("Parameter preparation changed command intent".into());
    }
    Ok(())
}


#[cfg(test)]
mod preparation_tests {
    use super::*;

    /// Preparation must retain every original field except the appended evidence.
    #[test]
    fn preparation_preserves_command_intent_and_requires_evidence() {
        let registry = Registry::compiled().unwrap();
        let name = "AssignParameterVersionCommand";
        let original = template(name).unwrap();
        let index = registry.describe(&kind(name)).unwrap().members.into_iter()
            .find(|(name, _, _)| name == "Evidence").unwrap().1;
        assert!(validate_prepared_command(&registry, name, &original, &original).is_err());
        let mut prepared = original.clone();
        if let Value::Array(slots) = &mut prepared {
            slots[index] = Value::Array(vec![0.into()]);
        }
        assert!(validate_prepared_command(&registry, name, &original, &prepared).is_ok());
        if let Value::Array(slots) = &mut prepared {
            slots[0] = uuid::Uuid::new_v4().to_string().into();
        }
        assert!(validate_prepared_command(&registry, name, &original, &prepared).is_err());
    }
}
