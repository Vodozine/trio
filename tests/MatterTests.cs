using System;
using Trio;
class MatterTests
{
    static void Check(bool ok, string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS " + name); }
    static void Main()
    {
        var b = new MatterBed(40,30,1);
        b.Paint(20,2,3,1); int sand = b.Count(1);
        for(int i=0;i<150;i++) b.Step();
        Check(b.Count(1)==sand && b.Cells[29*40+20]==1,"sand falls, piles, and is conserved");
        b.Clear(); b.Paint(20,2,4,2); int water=b.Count(2);
        for(int i=0;i<1500;i++) b.Step();
        int bottom=0; for(int x=0;x<40;x++) if(b.Cells[29*40+x]==2) bottom++;
        Check(bottom==40 && b.Count(2)==water,"water spreads across the floor and is conserved");
        b.Clear(); for(int x=0;x<40;x++) b.Cells[20*40+x]=3;
        b.Paint(20,2,3,2); water=b.Count(2);
        for(int i=0;i<300;i++) b.Step();
        bool contained=true; for(int i=21*40;i<b.Cells.Length;i++) contained &= b.Cells[i]==0;
        Check(contained && b.Count(3)==40 && b.Count(2)==water,"stone remains fixed and contains water");
        b = new MatterBed(1,8,2); b.Cells[0]=1; for(int i=1;i<8;i++) b.Cells[i]=2;
        for(int i=0;i<15;i++) b.Step();
        Check(b.Cells[7]==1 && b.Count(2)==7,"sand sinks through water without deleting it");
        b = new MatterBed(60,40,3); b.Paint(20,4,6,1); b.Paint(40,4,6,2); b.Paint(30,30,6,3);
        sand=b.Count(1); water=b.Count(2); int stone=b.Count(3);
        for(int i=0;i<1000;i++) b.Step();
        Check(b.Count(1)==sand && b.Count(2)==water && b.Count(3)==stone,"mixed bed conserves all materials over 1000 steps");
        var field=FieldParser.Parse("fields/sand.trio"); var spec=MatterSpec.Read(field);
        Check(spec!=null && field.TrueForAll(spec.Holds),"sand field vocabulary is supported");
        field.Reverse(); var reversed=MatterSpec.Read(field);
        Check(field.TrueForAll(reversed.Holds),"intention order does not change support");
        Check(!spec.Holds(new Intention { That="sand falling with fire" }),"unknown matter clauses remain unheld");
        Check(!spec.Holds(new Intention { There="outside the bed", That=MatterSpec.Water }),"outside intentions are never held");
        b.Clear(); Check(b.Count(0)==b.Cells.Length,"clear empties bed");
    }
}

