using System.Globalization;
using Lastro.Probes;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
return args switch
{
    ["fontes"] => Probes.Sources(),
    ["energia", var csv, var min] => Probes.EnergyConsistency(csv, double.Parse(min)),
    ["lacuna", var csv, var min] => Probes.EmiGap(csv, double.Parse(min)),
    ["gpu-custo", var csv, var blocks, var min] => Probes.GpuReadCost(csv, int.Parse(blocks), double.Parse(min)),
    ["discos", var csv, var min] => Probes.Disks(csv, double.Parse(min)),
    ["commit", var dir, var schema, var h] => Storage.CommitProbe(dir, schema, double.Parse(h)),
    ["banco-gera", var db, var schema, var years] => Storage.Generate(db, schema, int.Parse(years)),
    ["banco-consulta", var db] => Storage.Queries(db),
    _ => Usage(),
};

static int Usage()
{
    Console.WriteLine("fontes | energia csv min | lacuna csv min | gpu-custo csv blocos min | discos csv min | commit pasta esquema horas | banco-gera db esquema anos | banco-consulta db");
    return 1;
}
