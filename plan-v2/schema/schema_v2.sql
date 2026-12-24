-- Lastro, de v1 para v2. Só acrescenta. O serviço copia o banco antes de aplicar.
-- Amostra a cada 2 min de cada programa aberto: memória privada e quanto tempo esteve aberto desde a amostra anterior. Mesma retenção de raw.
CREATE TABLE app_mem(t INTEGER NOT NULL, app_id INTEGER NOT NULL REFERENCES app, open_ms INTEGER NOT NULL, ram_mib INTEGER NOT NULL,
  PRIMARY KEY(t, app_id)) STRICT, WITHOUT ROWID;                        -- T4 L11
ALTER TABLE app_min ADD COLUMN ram_mib_max INTEGER;                     -- L11
ALTER TABLE app_hour ADD COLUMN ram_mib_max INTEGER;
ALTER TABLE app_day ADD COLUMN ram_mib_max INTEGER;
-- S3 v1 contava "limite de potência" também com a placa parada (16 W, uso 0). A v2 exige uso de 50 % ou mais. O que a v1 mediu fica ausente, não vira zero.
UPDATE host_min SET gpu_thr_power_ms=NULL; UPDATE host_hour SET gpu_thr_power_ms=NULL; UPDATE host_day SET gpu_thr_power_ms=NULL;
INSERT OR IGNORE INTO method SELECT 'S3',2,'nvml',coalesce(max(t),0),'limite de potência só com uso de 50 % ou mais' FROM raw;
PRAGMA user_version=2;
