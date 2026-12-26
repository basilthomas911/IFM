import importlib.util,pathlib,unittest
path=pathlib.Path(__file__).with_name('Audit-StartupSubjectClosure.py');spec=importlib.util.spec_from_file_location('startup',path);audit=importlib.util.module_from_spec(spec);spec.loader.exec_module(audit)
class ClosureEvidenceTests(unittest.TestCase):
 def table(self,name,rows,schema='portfolio_financial'):return dict(schema=schema,table=name,rowCount=len(rows),rows=rows)
 def subject(self,*other):
  trade=[self.table(name,[],'trade') for name in ('trade_order','order_execution','order_execution_fill','trade_fill','established_trade','trade_position','trade_position_state','strategy_position_current','open_position_route')]
  return dict(noHeapTables=False,tables=trade+list(other))
 def test_zero_orders_cannot_release_known_standing_grant(self):
  grant=dict(status='Pending',amount=26001,kind='EsDailyStandingGrant')
  facts=audit.financial_facts(self.subject(self.table('financial_encumbrance',[grant])),dict(Cash=50000,Orders=[],Positions=[]))
  self.assertTrue(facts['NoTradeExposureObserved']);self.assertFalse(facts['NoOutstandingObligationsObserved']);self.assertFalse(facts['FinanciallyFlatAndResolved']);self.assertEqual(26001,facts['PendingFinancialEncumbrances'][0]['amount'])
 def test_empty_actual_database_and_absent_checkpoint_are_scoped_no_material_effect(self):
  facts=audit.financial_facts(dict(noHeapTables=True,tables=[]),None);self.assertTrue(facts['NoMaterialFinancialEffectsObserved']);self.assertFalse(facts['BrokerCheckpointPresent'])
 def test_held_capacity_is_not_flat_even_without_encumbrance_row(self):
  facts=audit.financial_facts(self.subject(self.table('capacity_usage',[dict(held=1,working=0,position=0)])),None);self.assertFalse(facts['NoOutstandingObligationsObserved'])
 def test_uncommitted_material_command_requires_review(self):
  row=dict(actorname='PortfolioFinancial',commandname='SubmitOrder',committedEventCount=0)
  facts=audit.financial_facts(self.subject(self.table('command_log_roots',[row],'public')),None);self.assertFalse(facts['NoOutstandingObligationsObserved']);self.assertFalse(facts['NoMaterialFinancialEffectsObserved'])
 def test_undelivered_outbox_cannot_be_discarded(self):
  facts=audit.financial_facts(self.subject(self.table('event_projector_outbox',[dict(status='Retrying')],'public')),None);self.assertFalse(facts['NoOutstandingObligationsObserved'])
 def test_truncated_rows_are_not_accepted(self):
  table=self.table('ledger_entry',[]);table['rowCount']=1
  with self.assertRaises(ValueError):audit.financial_facts(self.subject(table),None)
 def test_missing_material_trade_root_is_not_accepted(self):
  with self.assertRaises(ValueError):audit.financial_facts(dict(noHeapTables=False,tables=[]),None)
 def test_request_fingerprint_matches_normal_original_contract(self):
  value=dict(InitialCapitalUsd=50000,StartDate='2026-11-04',EndDateInclusive='2026-11-04',SourceManifestSha256='ef60ec5b652aeef473e400124cb398ccf2ec6718a615f4d361ed6348c2d867eb',StrategyPresetSha256='4ea4bc6975296a9256817e5cae8ccf0a959d8cbf9d3066b134466b5e0d8bd5c1')
  self.assertEqual('6409a5aa309747814bf54f7ad23a4034447b4b15fe0e779d2e6288abbac1bd14',audit.fingerprint(value))
if __name__=='__main__':unittest.main()
