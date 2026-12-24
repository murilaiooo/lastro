-- Lastro, de v3 para v4. Só acrescenta. O serviço copia o banco antes de aplicar (lastro-antes-da-v4.db).
-- O detalhe de 10 s (programas, memória, discos, rede por aplicativo, consumo próprio) e o quadro térmico vão na própria linha bruta.
-- Formato em src/Lastro.Core/TickLog.cs. app_tick, disk_tick, app_mem e net_tick ficam com o que já têm e vencem em 7 dias: quem lê soma os dois.
ALTER TABLE raw ADD COLUMN detail BLOB;

-- Térmica e ventilação (C1 a C3). Sem linha por sensor: um bloco compacto por grupo de cadência. Formato em src/Lastro.Core/Thermal/Blocks.cs
CREATE TABLE thermal_sensor(
  sensor_id INTEGER PRIMARY KEY, key_hash BLOB NOT NULL UNIQUE,           -- identidade da peça só como hash, igual a component
  source TEXT NOT NULL, hardware TEXT NOT NULL, name TEXT NOT NULL,
  kind INTEGER NOT NULL CHECK(kind IN(1,2,3)),                            -- 1 temperatura em 0,001 °C, 2 rotação em RPM, 3 acionamento em 0,1 %
  cadence_ms INTEGER NOT NULL CHECK(cadence_ms BETWEEN 1000 AND 600000),
  alias TEXT, favorite INTEGER NOT NULL DEFAULT 0 CHECK(favorite IN(0,1)), hidden INTEGER NOT NULL DEFAULT 0 CHECK(hidden IN(0,1)),
  first_utc_ms INTEGER NOT NULL, last_utc_ms INTEGER NOT NULL) STRICT;
CREATE TABLE thermal_group(                                               -- quais sensores, em que ordem. Nunca muda: sensor novo é revisão nova
  revision INTEGER PRIMARY KEY, from_t INTEGER NOT NULL, cadence_ms INTEGER NOT NULL, sensors BLOB NOT NULL, print BLOB NOT NULL UNIQUE) STRICT;
CREATE TABLE thermal_block(
  block_id INTEGER PRIMARY KEY, tier INTEGER NOT NULL CHECK(tier IN(0,1,2,3)),  -- 0 leituras, 1 minuto, 2 hora, 3 dia
  revision INTEGER NOT NULL REFERENCES thermal_group, t0 INTEGER NOT NULL, t1 INTEGER NOT NULL CHECK(t1>=t0), n INTEGER NOT NULL,
  cost INTEGER NOT NULL,                                                  -- bytes com páginas e índice, estimados para cima: é o que a cota conta
  body BLOB NOT NULL) STRICT;
CREATE INDEX thermal_block_time ON thermal_block(tier,t0);
CREATE TABLE thermal_pin(pin_id INTEGER PRIMARY KEY, t0 INTEGER NOT NULL, t1 INTEGER NOT NULL, reason TEXT NOT NULL CHECK(reason IN('incident','alert','session','user')), note TEXT) STRICT;
CREATE TABLE thermal_tier(tier INTEGER PRIMARY KEY, blocks INTEGER NOT NULL, cost INTEGER NOT NULL) STRICT, WITHOUT ROWID;   -- somas na mesma transação do bloco
CREATE TABLE thermal_flow(local_date INTEGER NOT NULL, tier INTEGER NOT NULL, added INTEGER NOT NULL, evicted INTEGER NOT NULL, on_ms INTEGER NOT NULL, sensors INTEGER NOT NULL,
  PRIMARY KEY(local_date, tier)) STRICT, WITHOUT ROWID;                   -- o que entrou, antes do que saiu: é daqui que sai a previsão
CREATE TABLE thermal_event(event_id INTEGER PRIMARY KEY, t INTEGER NOT NULL, utc_ms INTEGER NOT NULL, t1 INTEGER, kind TEXT NOT NULL,
  severity INTEGER NOT NULL CHECK(severity IN(0,1,2)), subject TEXT, detail TEXT NOT NULL) STRICT;                          -- alertas, limpeza da cota, perfil, calibração
CREATE INDEX thermal_event_utc ON thermal_event(utc_ms);
CREATE TABLE thermal_profile(revision INTEGER PRIMARY KEY, profile TEXT NOT NULL, name TEXT NOT NULL, hash BLOB NOT NULL, body TEXT NOT NULL,
  created_utc INTEGER NOT NULL, approved_utc INTEGER, origin TEXT NOT NULL CHECK(origin IN('user','import','default'))) STRICT;
CREATE INDEX thermal_profile_name ON thermal_profile(profile,revision);
CREATE TABLE thermal_calibration(control TEXT NOT NULL, utc_ms INTEGER NOT NULL, fingerprint TEXT NOT NULL, simulated INTEGER NOT NULL CHECK(simulated IN(0,1)), body TEXT NOT NULL,
  PRIMARY KEY(control, utc_ms)) STRICT, WITHOUT ROWID;
INSERT INTO thermal_tier VALUES(0,0,0),(1,0,0),(2,0,0),(3,0,0);
INSERT OR IGNORE INTO method SELECT 'C1',1,'provedor',coalesce(max(t),0),'temperatura por sensor, média pesada pelo tempo coberto' FROM raw;
INSERT OR IGNORE INTO method SELECT 'C2',1,'provedor',coalesce(max(t),0),'rotação lida do tacômetro' FROM raw;
INSERT OR IGNORE INTO method SELECT 'C3',1,'provedor',coalesce(max(t),0),'acionamento informado pelo controlador, não é rotação' FROM raw;
PRAGMA user_version=4;
