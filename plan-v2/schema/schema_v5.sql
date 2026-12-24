-- Lastro, de v4 para v5. Só acrescenta. O serviço copia o banco antes de aplicar (lastro-antes-da-v5.db).
-- Quadros de jogo (Fase 1): um minuto por linha, só enquanto um jogo está na frente. Formato do histograma em src/Lastro.Core/Frames/FrameHistogram.cs
CREATE TABLE frame_min(
  app_id INTEGER NOT NULL REFERENCES app, utc_ms INTEGER NOT NULL,       -- início do minuto, UTC
  frames INTEGER NOT NULL CHECK(frames>0), duration_us INTEGER NOT NULL CHECK(duration_us>0),
  not_shown INTEGER NOT NULL, stutters INTEGER NOT NULL, stutter_us INTEGER NOT NULL,
  present_mode TEXT, histogram BLOB NOT NULL,
  PRIMARY KEY(app_id, utc_ms)) STRICT, WITHOUT ROWID;
CREATE INDEX frame_min_utc ON frame_min(utc_ms);
INSERT OR IGNORE INTO method SELECT 'F1',1,'PresentMon 2.6.1',coalesce(max(t),0),'FPS = quadros ÷ tempo coberto; 1 % e 0,1 % baixos = 1000 ÷ percentil 99 e 99,9 do tempo de quadro; engasgo = mais que o dobro da mediana dos 30 anteriores e 8 ms acima dela' FROM raw;
PRAGMA user_version=5;
