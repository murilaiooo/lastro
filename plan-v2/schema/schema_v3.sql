-- Lastro, de v2 para v3. Só acrescenta. O serviço copia o banco antes de aplicar.
-- Rede por aplicativo (N2, N3). Os bytes de cada programa usam as colunas rx_b e tx_b que app_tick, app_min, app_hour e app_day já tinham.
-- Antes da primeira linha daqui elas são NULL: não era coletado. Com linha aqui e sem bytes do programa, ele não usou a rede.
--   cov_ms  tempo com a leitura de pé e sem perda        lost_ms tempo em que o Windows avisou perda: os bytes são um mínimo
--   rx_b    placas físicas no mesmo tempo (N1)            un_     vistos na camada dos programas, sem processo conhecido (N3)
--   vpn_    transporte da VPN pela placa: já contado em quem usou a VPN, fica fora da soma
CREATE TABLE net_tick(t INTEGER PRIMARY KEY, cov_ms INTEGER NOT NULL, lost_ms INTEGER NOT NULL, rx_b INTEGER NOT NULL, tx_b INTEGER NOT NULL,
  un_rx_b INTEGER NOT NULL, un_tx_b INTEGER NOT NULL, vpn_rx_b INTEGER NOT NULL, vpn_tx_b INTEGER NOT NULL) STRICT;        -- trechos de 10 s, mesma retenção de raw
CREATE TABLE net_min(t0 INTEGER PRIMARY KEY, cov_ms INTEGER NOT NULL, lost_ms INTEGER NOT NULL, rx_b INTEGER NOT NULL, tx_b INTEGER NOT NULL,
  un_rx_b INTEGER NOT NULL, un_tx_b INTEGER NOT NULL, vpn_rx_b INTEGER NOT NULL, vpn_tx_b INTEGER NOT NULL) STRICT;        -- mesma retenção de app_min
CREATE TABLE net_hour(utc_hour INTEGER PRIMARY KEY, cov_ms INTEGER NOT NULL, lost_ms INTEGER NOT NULL, rx_b INTEGER NOT NULL, tx_b INTEGER NOT NULL,
  un_rx_b INTEGER NOT NULL, un_tx_b INTEGER NOT NULL, vpn_rx_b INTEGER NOT NULL, vpn_tx_b INTEGER NOT NULL) STRICT;
CREATE TABLE net_day(local_date INTEGER PRIMARY KEY, cov_ms INTEGER NOT NULL, lost_ms INTEGER NOT NULL, rx_b INTEGER NOT NULL, tx_b INTEGER NOT NULL,
  un_rx_b INTEGER NOT NULL, un_tx_b INTEGER NOT NULL, vpn_rx_b INTEGER NOT NULL, vpn_tx_b INTEGER NOT NULL) STRICT;
INSERT OR IGNORE INTO method SELECT 'N2',1,'etw',coalesce(max(t),0),'TCP e UDP por processo, sem cabeçalhos, sem o que não saiu do PC' FROM raw;
INSERT OR IGNORE INTO method SELECT 'N3',1,'etw',coalesce(max(t),0),'bytes na camada dos programas sem processo conhecido' FROM raw;
PRAGMA user_version=3;
