# SB1 configuration-only capture

Nine managed role configurations are resolved with the actual .NET configuration providers, from newly built SB1 packages. No IFM service provider, application host Build/Start, broker/database connection, scheduler, task or UI is executed. The external inspection tool constructs framework configuration builders only. Manager selection/binding/validation uses the actual new manager assembly. Recovery-worker scope is its logging/environment configuration only.

`configuration-probe-spec.json` records exact inputs. API content root is the new SB1 API package. Scheduler/administration inspection explicitly selects the built SchedulerHost appsettings.json; this is not an allocated persisted scheduler deployment. Package-only overrides bind API/scheduler/native manager paths and recovery worker to SB1. Source configuration files and OS/user/machine environment are not modified. Provider-level key precedence, safe effective values and aggregate content hashes appear in `effective-managed-configuration.json`; private credentials/connection/token/key values and unknown environment entries are redacted. Actual bound manager process executable/working paths are retained.

These are prospective package inspection inputs. No session, handoff, case, grant, private capability, controller epoch or operational data owner is allocated. Configured persistent-owner paths are captured but never read/written. No current catalog export was performed: old DR1 or December18 catalog observations remain historical evidence, not the runtime-selected session policy.

`harness-configuration-boundary.json` records strict explicit-file input contracts; a supplied snapshot case/profile is not invented before SP02. The source appsettings identities and environment key names are in `configuration-input-inventory.json`.

UI FileSettings capture is complete for 17 keys using direct inclusion of the unchanged actual SB1 configuration.rs module and its SB1 serde_json/reqwest libraries. This is not full UI crate/package acceptance. External prepared source: C:/Users/basil/Documents/Codex/2026-12-14/i-x20/work/Sb1ConfigurationProbe/sb1_ui_configuration_probe.rs. It uses the actual new UI library and writes only safe known setting values/presence/origins, without UI/network startup. Final nine-role manager/provider capture was rerun after the UI package was staged; actual selected UI path exists inside SB1 and its SHA is recorded. No UI was started.


