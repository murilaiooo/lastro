using Lastro.Storage;
using Microsoft.Data.Sqlite;

namespace Lastro.Storage.Tests;

public class MetadataWriteTests
{
    [Fact]
    public void Repetir_metadados_identicos_nao_acrescenta_paginas_ao_wal()
    {
        var dir = Directory.CreateTempSubdirectory("lastro-wal");
        try
        {
            var file = Path.Combine(dir.FullName, "test.db");
            using var db = new Store(file);
            var id = db.Component("volume", "test", "Teste", 1);
            void Write(int value)
            {
                db.SetSetting("teste", value.ToString());
                db.AddVolume(id, 20261220, value, 100);
                db.AddEvents("test", value, [], null, 0);
            }
            db.Transaction(() => Write(10));
            long Size() => new FileInfo(file + "-wal").Length;
            long before = Size();
            for (int i = 0; i < 8; i++) db.Transaction(() => Write(10));
            long delta = Size() - before;
            db.Transaction(() => Write(11));
            Assert.Equal("11", db.Setting("teste"));
            Assert.Equal(11, db.Bookmark("test"));
            Assert.Throws<InvalidOperationException>(() => db.Transaction(() =>
            {
                Write(12);
                throw new InvalidOperationException();
            }));
            Assert.Equal("11", db.Setting("teste"));
            Assert.Equal(11, db.Bookmark("test"));
            Assert.Equal(0, delta);
        }
        finally { SqliteConnection.ClearAllPools(); dir.Delete(true); }
    }
}
