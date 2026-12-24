-- Lastro, de v5 para v6. Só acrescenta. O serviço copia o banco antes de aplicar (lastro-antes-da-v6.db).
-- Destinos por domínio (Fase 6, opcional, desligado por padrão). Uma linha por aplicativo, hora, domínio e como o nome foi sabido.
-- Nunca endereço, URL, conteúdo ou pacote. domain vazio = tráfego sem nome conhecido.
CREATE TABLE dest_hour(
  app_id INTEGER NOT NULL REFERENCES app, hour_utc INTEGER NOT NULL,   -- início da hora, UTC em ms
  domain TEXT NOT NULL, kind INTEGER NOT NULL CHECK(kind IN(0,1,2)),  -- 0 confirmado, 1 inferido, 2 sem nome
  rx INTEGER NOT NULL, tx INTEGER NOT NULL,
  PRIMARY KEY(app_id, hour_utc, domain, kind)) STRICT, WITHOUT ROWID;
CREATE INDEX dest_hour_utc ON dest_hour(hour_utc);
-- Aplicativos que a pessoa tirou do histórico de destinos
CREATE TABLE dest_skip(app_id INTEGER PRIMARY KEY REFERENCES app) STRICT;
-- Regra de engasgo da 1.6: 2,5 vezes a mediana e 20 ms acima dela
INSERT OR IGNORE INTO method SELECT 'F1',2,'PresentMon 2.6.1',coalesce(max(t),0),'FPS = quadros ÷ tempo coberto; 1 % e 0,1 % baixos = 1000 ÷ percentil 99 e 99,9 do tempo de quadro; engasgo = 2,5 vezes a mediana dos 30 anteriores e 20 ms acima dela, seguidos contam um' FROM raw;
PRAGMA user_version=6;
