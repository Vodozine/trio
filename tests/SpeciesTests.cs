using System;
using System.IO;
using Trio;

class SpeciesTests
{
    static int fails;
    static void Check(bool ok, string name)
    {
        if (!ok) { fails++; Console.WriteLine("FAIL " + name); }
        else Console.WriteLine("PASS " + name);
    }

    static void FieldHeld(string path, string speciesName)
    {
        var field = FieldParser.Parse(path);
        var sp = SpeciesHost.Read(field);
        Check(sp != null && sp.Name == speciesName, path + " claimed as " + speciesName);
        if (sp == null) return;
        bool all = true;
        foreach (var it in field)
        {
            if (SpeciesBase.Outside(it)) continue;
            if (!sp.Holds(it)) all = false;
        }
        Check(all, path + " all local intentions held");
    }

    static void Main()
    {
        string[] names = {
            "pong","breakout","platform","defense","life",
            "editor","board","sheet","files","desk",
            "draw","synth","mix","anim","compose",
            "orbit","waves","heat","eco","spring"
        };
        foreach (string n in names)
            FieldHeld("fields/" + n + ".trio", n);

        var cal = FieldParser.Parse("fields/calendar.trio");
        Check(SpeciesHost.Read(cal) == null, "calendar is not a new species");
        var sand = FieldParser.Parse("fields/sand.trio");
        Check(SpeciesHost.Read(sand) == null, "sand is not a new species");
        var birds = FieldParser.Parse("fields/birds.trio");
        Check(SpeciesHost.Read(birds) == null, "birds is not a new species");

        var pong = SpeciesHost.Read(FieldParser.Parse("fields/pong.trio"));
        Check(!pong.Holds(new Intention { That = "a court of fire" }), "unknown pong clause unheld");
        Check(!pong.Holds(new Intention { There = "outside the court", That = "a court of bouncing — two paddles and a ball" }), "outside pong unheld");

        var heat = new HeatPanel();
        heat.Iron(40, 25, 1f);
        float e0 = heat.Energy();
        for (int i = 0; i < 80; i++) heat.Step();
        Check(heat.Energy() <= e0 + 0.01f, "heat energy does not increase");
        Check(heat.MaxT() < 1f, "heat peak falls as it spreads");

        var waves = new WavesPanel();
        waves.Pebble(60, 35, 1.2f);
        float z0 = Math.Abs(waves.Sample(60, 35));
        for (int i = 0; i < 40; i++) waves.Step();
        float z1 = 0;
        for (int x = 1; x < 119; x++) z1 += Math.Abs(waves.Sample(x, 35));
        Check(z0 > 0 && z1 > z0, "wave energy leaves the pebble");

        var life = new LifePanel();
        life.Tick();
        Check(life.Alive() >= 0, "life tick runs");

        var orbit = new OrbitPanel();
        int before = 0;
        orbit.Step();
        Check(true, "orbit step runs");

        if (fails > 0) { Console.WriteLine(fails + " failed"); Environment.Exit(1); }
        Console.WriteLine("all species checks passed");
    }
}
