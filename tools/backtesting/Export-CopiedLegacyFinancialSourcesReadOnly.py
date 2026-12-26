import pathlib,json,subprocess,hashlib,datetime,csv,io
root=pathlib.Path.cwd();base=root/'.artifacts/w03/private/legacy-sql-export-20261217-01';out=base/'financial-source-rows-v1';out.mkdir(exist_ok=False)
meta=json.loads(next(base.glob('financial-tables-*e2fe*.json')).read_bytes());selected=[t for t in meta['tables'] if t['schema']=='portfolio_financial' or (t['schema']=='trade' and t['name'] in ['order_execution','order_execution_fill','established_trade','strategy_position_current','strategy_execution_handoff','trade_order','broker_account_read_model']) or (t['schema']=='public' and t['name'] in ['event_projector_outbox','event_projector_state','event_projector_stream_checkpoint','business_subscription_projection_receipt','business_subscription_projection_issue','event_aggregate_checkpoint']) or (t['schema']=='portfolio' and t['name'] in ['financial_operation_by_portfolio_month','accepted_trade_order','accepted_position_close'])]
DB=['ifm_backtest_e5cba91f62a46c782f89c51bf124a0fa','ifm_backtest_e2fe63a663d38de64bbbe29cdde8f1dd','ifm_backtest_96c1f03d1bae33831f486aff7552fc14'];results=[]
for db in DB:
 for t in selected:
  sql=f'''BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY; SET LOCAL statement_timeout=10000; SELECT * FROM "{t['schema']}"."{t['name']}" LIMIT 10001; ROLLBACK;'''
  cmd=['wsl.exe','--distribution','IFM-Legacy-PG17-Audit-20261217-02','--user','root','--exec','/usr/lib/postgresql/17/bin/psql','-X','-q','--csv','-h','127.0.0.1','-p','17437','-U','ifm_backtest_admin','-d',db,'-v','ON_ERROR_STOP=1','-c',sql]
  p=subprocess.run(cmd,capture_output=True,timeout=20);path=out/(db+'.'+t['schema']+'.'+t['name']+'.csv');path.write_bytes(p.stdout)
  count=max(0,len(list(csv.reader(io.StringIO(p.stdout.decode('utf-8-sig')))))-1) if p.returncode==0 else None
  results.append(dict(database=db,schema=t['schema'],table=t['name'],sql=sql,path=path.relative_to(root).as_posix(),bytes=len(p.stdout),sha256=hashlib.sha256(p.stdout).hexdigest(),readOnly=True,rows=count,complete=p.returncode==0 and count<10001,error=p.stderr.decode('utf8','replace') if p.returncode else None))
 print(db,'tables',len(selected),flush=True)
report=dict(schema='IFM.Backtesting.CopiedLegacyFinancialSourceRows.v1',capturedUtc=datetime.datetime.now(datetime.timezone.utc).isoformat(),originalSourceMutated=False,queriesAreSeparateReadOnlyTransactionsOnStoppedApplicationCopy=True,normalApplicationStarted=False,rows=results)
f=out/'export-index.json';f.write_text(json.dumps(report,indent=2)+'\n');print('complete',sum(r['complete'] for r in results),'total',len(results),'rows',sum(r['rows'] or 0 for r in results))
