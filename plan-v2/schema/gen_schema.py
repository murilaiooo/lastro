# Gera e testa schema_v1.sql
import sqlite3,sys,time,random
HOST="""awake_ms INTEGER NOT NULL -- T1
asleep_ms INTEGER NOT NULL -- T1
input_ms INTEGER NOT NULL -- T2 com alguém usando
present_ms INTEGER NOT NULL -- T2 provavelmente presente
noinput_ms INTEGER NOT NULL -- T2 sem entrada
locked_ms INTEGER NOT NULL -- T2 bloqueado
nosession_ms INTEGER NOT NULL -- T2 sem sessão
agentlost_ms INTEGER NOT NULL -- T2 agente sem sinal
cpu_mj INTEGER -- E1
cpu_cov_ms INTEGER NOT NULL -- Q1
cpu_mw_min INTEGER -- E2
cpu_mw_max INTEGER -- E2
cpu_win_ms INTEGER -- E2 janela do máximo
gpu_mj INTEGER -- E3
gpu_cov_ms INTEGER NOT NULL -- Q1
gpu_mw_min INTEGER -- E4
gpu_mw_max INTEGER -- E4
gpu_win_ms INTEGER -- E4 janela do máximo
both_cpu_mj INTEGER -- E5 só onde CPU e GPU têm leitura
both_gpu_mj INTEGER -- E5
both_cov_ms INTEGER NOT NULL -- E5
away_both_mj INTEGER -- E8 sem entrada, bloqueado ou sem sessão
away_both_cov_ms INTEGER NOT NULL -- E8
load_cov_ms INTEGER NOT NULL -- L1 L5 L6
cpu_busy_ms INTEGER -- L1 já dividido pelos processadores lógicos
cpu_busy_pm_max INTEGER -- L1
ram_mib_ms INTEGER -- L5 numerador da média
ram_mib_max INTEGER -- L5
commit_mib_max INTEGER -- L6
gpu_busy_ms INTEGER -- L3
gpu_busy_pm_max INTEGER -- L3
vram_mib_max INTEGER -- L7
gpu_c10_ms INTEGER -- S1 numerador, décimos de grau vezes ms
gpu_c10_max INTEGER -- S1
gpu_fan_pm_ms INTEGER -- S2
gpu_thr_power_ms INTEGER -- S3
gpu_thr_thermal_ms INTEGER -- S3
gpu_thr_other_ms INTEGER -- S3
net_cov_ms INTEGER NOT NULL -- N1
rx_b INTEGER -- N1
tx_b INTEGER -- N1
rx_bps_max INTEGER -- N1
tx_bps_max INTEGER -- N1""".split('\n')
APP="""fg_ms INTEGER NOT NULL DEFAULT 0 -- T3
run_ms INTEGER -- T4
cpu_ms INTEGER -- L2
gpu_ms INTEGER -- L4
io_rd_kib INTEGER -- L10
io_wr_kib INTEGER -- L10
rx_b INTEGER -- N2
tx_b INTEGER -- N2
rx_lan_b INTEGER -- N2
tx_lan_b INTEGER -- N2""".split('\n')
def cols(L): 
    o=[]
    for l in L:
        a,b=l.split(' -- ');o.append(f"  {a}, -- {b}")
    return '\n'.join(o)
S=f"""-- Lastro, esquema v1. Executável. A explicação está em DATABASE_DESIGN.md.
-- t, t0, t1: tempo do PC = boot_id * 2^36 + interrupt_ms. utc_ms: hora civil derivada, pode ser corrigida.
-- Unidades no nome: _ms, _mj (milijoule), _mw, _pm (por mil), _c10 (décimo de °C), _b, _kib, _mib.
PRAGMA page_size=4096;

-- Contexto -------------------------------------------------------------------
CREATE TABLE boot(
  boot_id INTEGER PRIMARY KEY CHECK(boot_id BETWEEN 1 AND 134217727),
  guid BLOB NOT NULL UNIQUE,
  start_utc_ms INTEGER NOT NULL,
  last_ms INTEGER,                 -- último sinal de vida, interrupt_ms. Atualizado no fechamento do minuto e na partida seguinte
  end_kind TEXT CHECK(end_kind IN('clean','unexpected','bugcheck','unknown')),
  end_utc_lo INTEGER, end_utc_hi INTEGER,
  imported INTEGER NOT NULL DEFAULT 0 CHECK(imported IN(0,1))) STRICT;
CREATE TABLE clock_map(
  boot_id INTEGER NOT NULL REFERENCES boot, from_ms INTEGER NOT NULL, offset_ms INTEGER NOT NULL,
  reason TEXT NOT NULL CHECK(reason IN('boot','sync','manual','backcast')),
  PRIMARY KEY(boot_id, from_ms)) STRICT, WITHOUT ROWID;
CREATE TABLE tz_history(from_utc_ms INTEGER PRIMARY KEY, tz TEXT NOT NULL) STRICT;
CREATE TABLE epoch(epoch_id INTEGER PRIMARY KEY, from_t INTEGER NOT NULL UNIQUE,
  fingerprint BLOB NOT NULL, reason TEXT NOT NULL) STRICT;
CREATE TABLE epoch_fact(epoch_id INTEGER NOT NULL REFERENCES epoch, component TEXT NOT NULL, key TEXT NOT NULL,
  value TEXT NOT NULL, PRIMARY KEY(epoch_id, component, key)) STRICT, WITHOUT ROWID;
CREATE TABLE method(metric TEXT NOT NULL, version INTEGER NOT NULL, source TEXT NOT NULL, from_t INTEGER NOT NULL,
  notes TEXT, PRIMARY KEY(metric, version)) STRICT, WITHOUT ROWID;
CREATE TABLE component(component_id INTEGER PRIMARY KEY, kind TEXT NOT NULL CHECK(kind IN('cpu','gpu','nvme','sata','volume','nic','ram','board')),
  key_hash BLOB NOT NULL UNIQUE, name TEXT NOT NULL, first_utc_ms INTEGER NOT NULL, last_utc_ms INTEGER NOT NULL) STRICT;

-- Medidas do PC ----------------------------------------------------------------
-- Uma linha a cada 2 s. Contadores ABSOLUTOS: a última linha basta para continuar depois de reiniciar o serviço.
CREATE TABLE raw(
  t INTEGER PRIMARY KEY, epoch_id INTEGER NOT NULL REFERENCES epoch,
  flags INTEGER NOT NULL,          -- bit0 jogo, bit1 pausado, bit2 hora incerta, bit3 tela cheia, bit4 mídia, bit5 tela desligada
  state INTEGER NOT NULL,          -- 1 input, 2 present, 3 noinput, 4 locked, 5 nosession, 6 agentlost
  fg_app_id INTEGER REFERENCES app,
  unbiased_ms INTEGER NOT NULL,
  cpu_pwh INTEGER, cpu_src_100ns INTEGER,   -- energia e carimbo de tempo do próprio EMI
  gpu_mj INTEGER, gpu_mw INTEGER, gpu_c INTEGER, gpu_util INTEGER, gpu_fan INTEGER, gpu_pstate INTEGER,
  gpu_clk_mhz INTEGER, gpu_thr INTEGER, vram_mib INTEGER,
  sys_idle_100ns INTEGER, sys_total_100ns INTEGER,
  ram_mib INTEGER, commit_mib INTEGER,
  nvme0_c INTEGER, nvme1_c INTEGER,
  disk_rd_b INTEGER, disk_wr_b INTEGER, disk_busy_pm INTEGER, disk_busy_id INTEGER REFERENCES component,
  rx_b INTEGER, tx_b INTEGER, link_mbps INTEGER) STRICT;
CREATE TABLE app_tick(               -- a cada 10 s, só apps com atividade. 7 dias
  t INTEGER NOT NULL, app_id INTEGER NOT NULL REFERENCES app,
  run_ms INTEGER, cpu_ms INTEGER, gpu_ms INTEGER, io_rd_kib INTEGER, io_wr_kib INTEGER,
  rx_b INTEGER, tx_b INTEGER, rx_lan_b INTEGER, tx_lan_b INTEGER, PRIMARY KEY(t, app_id)) STRICT, WITHOUT ROWID;
CREATE TABLE disk_tick(              -- a cada 10 s, contadores ABSOLUTOS por disco. 7 dias
  t INTEGER NOT NULL, component_id INTEGER NOT NULL REFERENCES component,
  rd_b INTEGER, wr_b INTEGER, idle_100ns INTEGER, c INTEGER, PRIMARY KEY(t, component_id)) STRICT, WITHOUT ROWID;
CREATE TABLE counter_segment(source TEXT NOT NULL, from_t INTEGER NOT NULL,
  reason TEXT NOT NULL CHECK(reason IN('boot','decrease','driver','resume','device','implausible')),
  PRIMARY KEY(source, from_t)) STRICT, WITHOUT ROWID;
CREATE TABLE bulk_delta(             -- energia ou bytes de uma lacuna: total conhecido, distribuição não. Para sempre
  source TEXT NOT NULL CHECK(source IN('cpu','gpu','rx','tx')), t0 INTEGER NOT NULL, t1 INTEGER NOT NULL CHECK(t1>t0),
  amount INTEGER NOT NULL, lower_bound INTEGER NOT NULL DEFAULT 0,
  PRIMARY KEY(source, t0)) STRICT, WITHOUT ROWID;

CREATE TABLE host_min(
  t0 INTEGER PRIMARY KEY, len_ms INTEGER NOT NULL, utc_ms INTEGER NOT NULL, epoch_id INTEGER NOT NULL REFERENCES epoch,
  flags INTEGER NOT NULL,          -- bit0 parcial, bit1 hora incerta, bit2 jogo
{cols(HOST)}
  CHECK(awake_ms+asleep_ms=len_ms),
  CHECK(input_ms+present_ms+noinput_ms+locked_ms+nosession_ms+agentlost_ms=awake_ms),
  CHECK(both_cov_ms<=cpu_cov_ms AND both_cov_ms<=gpu_cov_ms)) STRICT;
CREATE INDEX host_min_utc ON host_min(utc_ms);
CREATE TABLE host_hour(
  utc_hour INTEGER PRIMARY KEY, epochs INTEGER NOT NULL, flags INTEGER NOT NULL,
{cols(HOST).rstrip()}
  minutes INTEGER NOT NULL) STRICT;
CREATE TABLE host_day(
  local_date INTEGER PRIMARY KEY, tz TEXT NOT NULL, epochs INTEGER NOT NULL, flags INTEGER NOT NULL,
{cols(HOST)}
  minutes INTEGER NOT NULL) STRICT;
CREATE TABLE disk_min(t0 INTEGER NOT NULL, component_id INTEGER NOT NULL REFERENCES component, cov_ms INTEGER NOT NULL,
  rd_kib INTEGER, wr_kib INTEGER, busy_ms INTEGER, busy_pm_max INTEGER, c10_ms INTEGER, c10_cov_ms INTEGER, c10_max INTEGER,
  PRIMARY KEY(t0, component_id)) STRICT, WITHOUT ROWID;                 -- L8 L9 S4
CREATE TABLE disk_hour(utc_hour INTEGER NOT NULL, component_id INTEGER NOT NULL REFERENCES component, cov_ms INTEGER NOT NULL,
  rd_kib INTEGER, wr_kib INTEGER, busy_ms INTEGER, busy_pm_max INTEGER, c10_ms INTEGER, c10_cov_ms INTEGER, c10_max INTEGER,
  PRIMARY KEY(utc_hour, component_id)) STRICT, WITHOUT ROWID;
CREATE TABLE disk_day(local_date INTEGER NOT NULL, component_id INTEGER NOT NULL REFERENCES component, cov_ms INTEGER NOT NULL,
  rd_kib INTEGER, wr_kib INTEGER, busy_ms INTEGER, busy_pm_max INTEGER, c10_ms INTEGER, c10_cov_ms INTEGER, c10_max INTEGER,
  PRIMARY KEY(local_date, component_id)) STRICT, WITHOUT ROWID;
CREATE TABLE health_sample(component_id INTEGER NOT NULL REFERENCES component, utc_ms INTEGER NOT NULL, state TEXT,
  wear_pct INTEGER, written_b INTEGER, read_b INTEGER, power_h INTEGER, unsafe_stops INTEGER, media_errors INTEGER,
  PRIMARY KEY(component_id, utc_ms)) STRICT, WITHOUT ROWID;             -- S5 S6
CREATE TABLE volume_sample(component_id INTEGER NOT NULL REFERENCES component, local_date INTEGER NOT NULL,
  free_b INTEGER NOT NULL, total_b INTEGER NOT NULL, PRIMARY KEY(component_id, local_date)) STRICT, WITHOUT ROWID; -- S7
CREATE TABLE self_min(t0 INTEGER PRIMARY KEY, cpu_us INTEGER NOT NULL, priv_kib INTEGER NOT NULL, written_kib INTEGER NOT NULL,
  late_ms_max INTEGER NOT NULL, commit_us_max INTEGER NOT NULL) STRICT; -- Q2, 90 dias
CREATE TABLE gap(source TEXT NOT NULL, t0 INTEGER NOT NULL, t1 INTEGER,
  reason TEXT NOT NULL CHECK(reason IN('not_present','access_denied','timeout','driver_reset','paused','not_scheduled','collector_down','recovered','disk_full')),
  PRIMARY KEY(source, t0)) STRICT, WITHOUT ROWID;
CREATE TABLE overlay_span(layer TEXT NOT NULL CHECK(layer IN('game','media','fullscreen','display_off','link')),
  t0 INTEGER NOT NULL, t1 INTEGER, value TEXT, PRIMARY KEY(layer, t0)) STRICT, WITHOUT ROWID; -- N4 e camadas. Nunca somam tempo

-- Aplicativos --------------------------------------------------------------------
CREATE TABLE app(app_id INTEGER PRIMARY KEY, key_hash BLOB NOT NULL UNIQUE, name TEXT NOT NULL,
  kind TEXT NOT NULL CHECK(kind IN('app','game','ai','system','service','vm','other_account','private','unidentified','others')),
  merged_into INTEGER REFERENCES app) STRICT;
CREATE TABLE app_min(t0 INTEGER NOT NULL, app_id INTEGER NOT NULL REFERENCES app,
{cols(APP)}
  PRIMARY KEY(t0, app_id)) STRICT, WITHOUT ROWID;
CREATE TABLE app_hour(utc_hour INTEGER NOT NULL, app_id INTEGER NOT NULL REFERENCES app,
{cols(APP)}
  PRIMARY KEY(utc_hour, app_id)) STRICT, WITHOUT ROWID;
CREATE TABLE app_day(local_date INTEGER NOT NULL, app_id INTEGER NOT NULL REFERENCES app,
{cols(APP)}
  PRIMARY KEY(local_date, app_id)) STRICT, WITHOUT ROWID;

-- Significado --------------------------------------------------------------------
CREATE TABLE event(event_id INTEGER PRIMARY KEY, record_key TEXT NOT NULL UNIQUE, utc_ms INTEGER NOT NULL, t INTEGER,
  kind TEXT NOT NULL, severity INTEGER NOT NULL CHECK(severity IN(0,1,2)), fields TEXT NOT NULL, imported INTEGER NOT NULL) STRICT;
CREATE INDEX event_utc ON event(utc_ms);
CREATE TABLE incident(incident_id INTEGER PRIMARY KEY, kind TEXT NOT NULL,
  dead_boot_id INTEGER UNIQUE REFERENCES boot,            -- um desligamento inesperado por partida que morreu
  event_id INTEGER UNIQUE REFERENCES event, utc_lo INTEGER NOT NULL, utc_hi INTEGER NOT NULL,
  answer TEXT CHECK(answer IN('went_black','froze','outage','unknown')), answered_utc_ms INTEGER, note TEXT, context TEXT,
  CHECK(dead_boot_id IS NOT NULL OR event_id IS NOT NULL)) STRICT;
CREATE INDEX incident_utc ON incident(utc_lo);
CREATE TABLE keep_range(t0 INTEGER PRIMARY KEY, t1 INTEGER NOT NULL, incident_id INTEGER NOT NULL REFERENCES incident) STRICT;
CREATE TABLE change(change_id INTEGER PRIMARY KEY, utc_lo INTEGER NOT NULL, utc_hi INTEGER NOT NULL, component TEXT NOT NULL,
  old TEXT, new TEXT, imported INTEGER NOT NULL) STRICT;
CREATE INDEX change_utc ON change(utc_lo);
CREATE TABLE session(session_id INTEGER PRIMARY KEY, kind TEXT NOT NULL CHECK(kind IN('game','ai','download','saved')),
  app_id INTEGER REFERENCES app, t0 INTEGER NOT NULL, t1 INTEGER NOT NULL, utc_ms INTEGER NOT NULL, epoch_id INTEGER NOT NULL REFERENCES epoch,
  rule_version INTEGER NOT NULL, edited INTEGER NOT NULL DEFAULT 0, summary TEXT NOT NULL) STRICT;
CREATE INDEX session_utc ON session(utc_ms);
CREATE INDEX session_app ON session(app_id, utc_ms);
CREATE TABLE annotation(annotation_id INTEGER PRIMARY KEY, utc_lo INTEGER NOT NULL, utc_hi INTEGER NOT NULL, text TEXT NOT NULL) STRICT;
CREATE TABLE tariff(valid_from INTEGER PRIMARY KEY, currency TEXT NOT NULL, schedule TEXT NOT NULL) STRICT;
CREATE TABLE insight(insight_id INTEGER PRIMARY KEY, rule TEXT NOT NULL, rule_version INTEGER NOT NULL, utc_ms INTEGER NOT NULL,
  body TEXT NOT NULL, vote INTEGER CHECK(vote IN(-1,1))) STRICT;
CREATE TABLE usage_count(local_month INTEGER NOT NULL, view TEXT NOT NULL, opens INTEGER NOT NULL, PRIMARY KEY(local_month, view)) STRICT, WITHOUT ROWID;
CREATE TABLE bookmark(channel TEXT PRIMARY KEY, xml TEXT NOT NULL) STRICT;
CREATE TABLE setting(key TEXT PRIMARY KEY, value TEXT NOT NULL) STRICT;
PRAGMA user_version=1;
"""
open('schema_v1.sql','w',encoding='utf-8',newline='\n').write(S)
d=sqlite3.connect(':memory:');d.execute('pragma foreign_keys=on');d.executescript(S)
print('tables',d.execute("select count(*) from sqlite_master where type='table'").fetchone(), sqlite3.sqlite_version)
# larguras
B=1<<36;d.execute("insert into boot(boot_id,guid,start_utc_ms) values(185,x'01',0)")
d.execute("insert into epoch values(1,0,x'01','x')");R=random.Random(1)
for i in range(1,101): d.execute("insert into app values(?,?,?,'app',null)",(i,bytes([i]),'a%d'%i))
for i in range(1,6): d.execute("insert into component values(?,'nvme',?,?,0,0)",(i,bytes([i]),'d'))
def size(): d.commit();return d.execute('select (select * from pragma_page_count)-(select * from pragma_freelist_count)').fetchone()[0]*4096
def fill(tab,n,f):
    a=size();c=[r[1] for r in d.execute(f'pragma table_info({tab})')]
    d.executemany(f"insert into {tab} values({','.join('?'*len(c))})",(f(i,c) for i in range(n)));b=size();print(tab,round((b-a)/n,1),'B/linha');return (b-a)/n
def raw(i,c):
    v=dict(t=185*B+i*2000,epoch_id=1,flags=0,state=1,fg_app_id=3,unbiased_ms=i*2000,cpu_pwh=int(2e14+i*3.3e10),cpu_src_100ns=i*20000000,gpu_mj=90000000+i*35000,gpu_mw=17000,gpu_c=39,gpu_util=5,gpu_fan=0,gpu_pstate=8,gpu_clk_mhz=900,gpu_thr=1,vram_mib=1900,sys_idle_100ns=int(6e11+i*5e8),sys_total_100ns=int(6.4e11+i*6.4e8),ram_mib=14000,commit_mib=22000,nvme0_c=35,nvme1_c=26,disk_rd_b=int(8e10+i*9e4),disk_wr_b=int(6e10+i*2e6),disk_busy_pm=3,disk_busy_id=1,rx_b=int(9e9+i*2e5),tx_b=int(2e9+i*3e4),link_mbps=1000);return [v[k] for k in c]
def host(i,c):
    v=dict(t0=185*B+i*60000,len_ms=60000,utc_ms=1765000000000+i*60000,epoch_id=1,flags=0,awake_ms=60000,input_ms=60000,utc_hour=490000+i,local_date=20000+i,tz='America/Sao_Paulo',epochs=1,minutes=60)
    o=[]
    for k in c:
        if k in v:o.append(v[k])
        elif k in('asleep_ms','present_ms','noinput_ms','locked_ms','nosession_ms','agentlost_ms','away_both_mj','away_both_cov_ms'):o.append(0)
        elif k.endswith('cov_ms'):o.append(60000)
        elif k.endswith('_ms') and 'win' not in k:o.append(R.randint(0,30000000) if 'c10' in k or 'mib' in k else R.randint(0,60000))
        elif k.endswith('_b') or 'bps' in k:o.append(R.randint(0,40000000))
        elif k.endswith('_mj'):o.append(R.randint(1000000,9000000))
        else:o.append(R.randint(0,60000))
    return o
def app(i,c): 
    n=25;return [185*B+(i//n)*60000,i%n+1,0,60000,R.randint(0,60000),0,R.randint(0,3000),R.randint(0,3000),R.randint(0,900000),R.randint(0,90000),0,0]
w={}
w['raw']=fill('raw',50000,raw);w['host_min']=fill('host_min',50000,host);w['app_min']=fill('app_min',100000,app)
w['app_tick']=fill('app_tick',100000,lambda i,c:[185*B+(i//12)*10000,i%12+1,10000,R.randint(0,9999),0,R.randint(0,999),R.randint(0,999),R.randint(0,99999),R.randint(0,9999),0,0])
w['disk_tick']=fill('disk_tick',60000,lambda i,c:[185*B+(i//5)*10000,i%5+1,int(8e10+i*9e4),int(6e10+i*2e6),int(6e11+i*1e8),35])
w['disk_min']=fill('disk_min',60000,lambda i,c:[185*B+(i//5)*60000,i%5+1,60000,R.randint(0,90000),R.randint(0,90000),R.randint(0,3000),50,21000000,60000,360])
app60=lambda i,c:[490000+i//60,i%60+1]+app(i,c)[2:]
w['app_hour']=fill('app_hour',60000,app60);w['app_day']=fill('app_day',60000,lambda i,c:[20000+i//100,i%100+1]+app(i,c)[2:])
def tot(days,f,host_forever=True):
    r=min(days,7);m=min(days,90)
    x=r*43200*f*w['raw']+r*8640*12*f*w['app_tick']+r*8640*5*f*w['disk_tick']+days*24*5*f*w['disk_min']+days*1440*f*(w['host_min']+5*w['disk_min'])+m*1440*25*f*w['app_min']+days*24*60*f*w['app_hour']+days*100*w['app_day']+days*24*f*300+days*(400+5*70)+days/365*10e6
    return x*1.15/1e6
for f in(1,.66): print(f,[round(tot(x,f)) for x in(30,365,1095,1825,3650)])
