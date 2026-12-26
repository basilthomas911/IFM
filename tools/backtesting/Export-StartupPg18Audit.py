"""Read-only SELECT export from a verified NEW PG18 audit copy. Never starts/writes the original cluster."""
import datetime,hashlib,json,os,pathlib,re,socket,subprocess
ROOT=pathlib.Path(__file__).resolve().parents[2]
private=ROOT/'.artifacts/w04/private/startup-pg18-audit-v1'
source_meta=json.loads((ROOT/'.artifacts/blocker-resolution/evidence/portable-postgres-owned-cluster.json').read_text())
copy=json.loads((private/'copy-proof.json').read_text())
data=pathlib.Path(copy['destination']).resolve();binary=pathlib.Path(source_meta['Bin']);source=pathlib.Path(source_meta['Data']).resolve()
if data==source or not data.is_relative_to(private) or not copy['sourceIdentityUnchanged'] or not copy['perFileSourceSha256AndDestinationReadback']:raise ValueError('Verified disjoint audit copy required')
port=27438
with socket.socket() as check:check.bind(('127.0.0.1',port))
check=subprocess.run(['powershell','-NoProfile','-Command',"@(Get-Process postgres -ErrorAction SilentlyContinue).Count"],capture_output=True,text=True,creationflags=0x08000000,check=True)
if check.stdout.strip()!='0':raise ValueError('Another native Windows PostgreSQL process is running')
admin=json.loads(pathlib.Path(source_meta['CredentialFile']).read_text())['userid']
if not re.fullmatch('[A-Za-z0-9_]+',admin):raise ValueError('Bounded original administrative identity required')
env={key:value for key,value in os.environ.items() if not key.upper().startswith('PG')}
env.update(PGCLIENTENCODING='UTF8',PGCONNECT_TIMEOUT='5',PGOPTIONS='-c default_transaction_read_only=on -c statement_timeout=15000 -c lock_timeout=3000')
def tool(name,args,timeout=45):
    if name=='pg_ctl':
        # Windows server descendants can inherit pipe handles. A pipe EOF is not
        # a pg_ctl completion signal; retain a real file instead of waiting on it.
        with (private/'pg_ctl-lifecycle.log').open('a',encoding='utf-8') as log:
            result=subprocess.run([str(binary/(name+'.exe')),*args],stdout=log,stderr=subprocess.STDOUT,env=env,timeout=timeout,creationflags=0x08000000)
        if result.returncode:raise RuntimeError('pg_ctl failed; inspect protected lifecycle log')
        return ''
    result=subprocess.run([str(binary/(name+'.exe')),*args],capture_output=True,text=True,encoding='utf-8',env=env,timeout=timeout,creationflags=0x08000000)
    if result.returncode:raise RuntimeError(name+' failed; retained private diagnostics only: '+result.stderr[:500])
    return result.stdout
def sql(database,text,name):
    path=private/(name+'.sql');path.write_text(text,encoding='utf-8')
    return tool('psql',['-X','-q','-t','-A','-w','-v','ON_ERROR_STOP=1','-h','127.0.0.1','-p',str(port),'-U',admin,'-d',database,'-f',str(path)])
def identifier(value):return '"'+value.replace('"','""')+'"'
def literal(value):return "'"+value.replace("'","''")+"'"
configuration=private/'audit-postgresql.conf';hba=private/'audit-pg_hba.conf';ident=private/'audit-pg_ident.conf'
hba.write_text('host all '+admin+' 127.0.0.1/32 trust\nhost all all 0.0.0.0/0 reject\n',encoding='utf-8');ident.write_text('# Isolated audit has no mappings.\n')
configuration.write_text("data_directory = "+literal(data.as_posix())+"\nhba_file = "+literal(hba.as_posix())+"\nident_file = "+literal(ident.as_posix())+"\nlisten_addresses = '127.0.0.1'\nport = 27438\ndefault_transaction_read_only = on\nautovacuum = off\nshared_preload_libraries = ''\nsession_preload_libraries = ''\nlocal_preload_libraries = ''\narchive_mode = off\narchive_command = ''\nrestore_command = ''\nprimary_conninfo = ''\nmax_connections = 24\nmax_worker_processes = 0\nmax_wal_senders = 0\nwal_level = minimal\nssl = off\nfsync = on\nsynchronous_commit = on\nfull_page_writes = on\nlogging_collector = off\nlog_statement = none\ntimezone = 'UTC'\n",encoding='utf-8')
started=False;proof={'schema':'IFM.StartupPg18ReadonlyAuditExport.v1','sourceOriginalStarted':False,'sourceOriginalModified':False,'auditData':str(data),'port':port,'startedAtUtc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'exports':[]}
try:
    options='-c config_file="'+configuration.as_posix()+'" -c listen_addresses=127.0.0.1 -c port=27438 -c default_transaction_read_only=on -c autovacuum=off -c shared_preload_libraries= -c session_preload_libraries= -c local_preload_libraries= -c archive_command= -c restore_command= -c primary_conninfo='
    started=True
    tool('pg_ctl',['-D',str(data),'-l',str(private/'server.log'),'-o',options,'-w','-t','30','start'])
    server=json.loads(sql('postgres',"SELECT json_build_object('dataDirectory',current_setting('data_directory'),'systemId',(SELECT system_identifier::text FROM pg_control_system()),'readOnly',current_setting('transaction_read_only'),'defaultReadOnly',current_setting('default_transaction_read_only'),'serverVersion',current_setting('server_version_num'),'address',inet_server_addr(),'port',inet_server_port());",'server-identity'))
    if pathlib.Path(server['dataDirectory']).resolve()!=data or server['systemId']!='7720275653785951660' or server['readOnly']!='on' or server['defaultReadOnly']!='on' or server['address']!='127.0.0.1' or server['port']!=port:raise ValueError('Actual isolated server identity did not match')
    proof['server']=server
    scope=json.loads((ROOT/'.artifacts/w03/evidence/known-control-namespace-scope-audit-v1.json').read_text())
    names=[row['database'] for row in scope['rows']]
    if len(names)!=16 or len(set(names))!=16 or any(not re.fullmatch('ifm_backtest_[0-9a-f]{32}',name) for name in names):raise ValueError('Exact sixteen requested namespaces required')
    databases=json.loads(sql('postgres',"SELECT coalesce(json_agg(t),'[]'::json) FROM (SELECT datname,oid::text,pg_get_userbyid(datdba) AS owner,shobj_description(oid,'pg_database') AS owner_comment FROM pg_database WHERE datname IN ("+','.join(map(literal,names))+") ORDER BY datname)t;",'database-identities'))
    (private/'database-identities.json').write_text(json.dumps(databases,indent=2))
    if {row['datname'] for row in databases}!=set(names):raise ValueError('Requested original database identity missing')
    for subject in scope['rows']:
        db=subject['database'];run=subject['runId'];prefix='subject-'+run+'-v3'
        tables=json.loads(sql(db,"SELECT coalesce(json_agg(t),'[]'::json) FROM (SELECT n.nspname AS schema,c.relname AS name,c.relpersistence AS persistence FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE c.relkind='r' AND n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname NOT LIKE 'pg_toast%' ORDER BY n.nspname,c.relname)t;",prefix+'-tables'))
        selected=[row for row in tables if row['schema'] in ('portfolio_financial','trade') or re.search('outbox|recover|pending|submission|broker',row['name'])]
        if len(selected)>160:raise ValueError('Bounded owning table coverage required')
        statements=[]
        for table in selected:
            relation=identifier(table['schema'])+'.'+identifier(table['name']);limit=10001 if table['schema'] in ('portfolio_financial','trade') else 257
            statements.append("SELECT json_build_object('schema',"+literal(table['schema'])+",'table',"+literal(table['name'])+",'rowCount',(SELECT count(*) FROM "+relation+"),'exportLimit',"+str(limit)+",'rows',(SELECT coalesce(jsonb_agg(row_json ORDER BY row_json::text),'[]'::jsonb) FROM (SELECT to_jsonb(t) row_json FROM "+relation+" t LIMIT "+str(limit)+") q))")
        keys={(row['schema'],row['name']) for row in tables}
        if ('public','command_log') in keys:
            statements.append("SELECT json_build_object('schema','public','table','command_log_roots','rowCount',(SELECT count(*) FROM public.command_log),'exportLimit',100001,'rows',(SELECT coalesce(jsonb_agg(v ORDER BY v::text),'[]'::jsonb) FROM (SELECT (to_jsonb(c)-'commanddata'-'commandpayload'-'commandpayloadsha256')||jsonb_build_object('commandDataSha256',encode(sha256(convert_to(coalesce(to_jsonb(c)->>'commanddata',''),'UTF8')),'hex'),'commandPayloadSha256',encode(sha256(decode(substring(to_jsonb(c)->>'commandpayload' from 3),'hex')),'hex'),'committedEventCount',(SELECT count(*) FROM public.event_log e WHERE e.commandid=c.commandid)) v FROM public.command_log c LIMIT 100001) q))")
        if ('public','event_log') in keys:
            statements.append("SELECT json_build_object('schema','public','table','event_log_roots','rowCount',(SELECT count(*) FROM public.event_log),'exportLimit',100001,'rows',(SELECT coalesce(jsonb_agg(v ORDER BY v::text),'[]'::jsonb) FROM (SELECT (to_jsonb(e)-'eventpayload')||jsonb_build_object('eventPayloadSha256',encode(sha256(e.eventpayload),'hex'),'eventStream',s.eventstream,'eventName',n.eventname,'eventTypeName',n.eventtypename) v FROM public.event_log e JOIN public.event_stream_id s USING(eventstreamid) JOIN public.event_name_id n USING(eventnameid) LIMIT 100001) q))")
        result=sql(db,'BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;\n'+'\nUNION ALL\n'.join(statements)+';\nCOMMIT;',prefix+'-facts') if statements else ''
        rows=[]
        for line in result.splitlines():
            if line.strip() in ('','BEGIN','COMMIT'):continue
            rows.append(json.loads(line))
        output=private/(prefix+'-financial-originals.json');payload=json.dumps({'runId':run,'generation':1,'database':db,'databaseIdentity':next(row for row in databases if row['datname']==db),'tableRoster':tables,'noHeapTables':len(tables)==0,'tables':rows},indent=2).encode()
        if output.exists() and json.loads(output.read_text()).get('tableRoster') is None:
            retained=output.with_name(output.stem+'-initial-scope.json')
            if retained.exists():raise ValueError('Initial-scope original already retained')
            output.rename(retained)
        if output.exists() and output.read_bytes()!=payload:raise ValueError('Retained SQL original changed')
        if not output.exists():output.write_bytes(payload)
        proof['exports'].append({'runId':run,'generation':1,'database':db,'path':str(output),'bytes':output.stat().st_size,'sha256':hashlib.sha256(output.read_bytes()).hexdigest(),'tables':len(rows),'boundedRawRowsComplete':all(row['rowCount']<=row['exportLimit'] for row in rows)})
        print(json.dumps({'phase':'ReadOnlySubjectExported','runId':run,'tables':len(rows)}),flush=True)
finally:
    if started and (data/'postmaster.pid').exists():
        tool('pg_ctl',['-D',str(data),'-m','fast','-w','-t','30','stop']);proof['auditStopped']=True
    proof['finishedAtUtc']=datetime.datetime.now(datetime.timezone.utc).isoformat()
    (private/'audit-export-proof-v3.json').write_text(json.dumps(proof,indent=2),encoding='utf-8')
print(json.dumps({'phase':'StoppedAuditExportComplete','subjects':len(proof['exports']),'proof':str(private/'audit-export-proof-v3.json')}),flush=True)
