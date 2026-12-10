using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Trio;

// Part 3, Windows: Mother-held environment + [harbour.name] ship drive the native grant.
class HarbourTests
{
    static int passed;
    static void Check(bool ok,string name) {if(!ok) throw new Exception("FAIL "+name);passed++;Console.WriteLine("PASS "+name);}
    static string Field(string dir,string name,string text) {string p=Path.Combine(dir,name);File.WriteAllText(p,text);return p;}

    static int Main(string[] args)
    {
        try {
            string ships=Path.GetFullPath(args[0]);
            string scratch=Path.Combine(Path.GetTempPath(),"trio-harbour-"+Guid.NewGuid().ToString("N"));
            string store=Path.Combine(scratch,"store"),harbour=Path.Combine(store,"harbour");
            Directory.CreateDirectory(harbour);
            foreach(var n in new[]{"crc32-le","crc32-be"}) File.Copy(Path.Combine(ships,n+".trioshp"),Path.Combine(harbour,n+".trioshp"));
            File.WriteAllLines(Path.Combine(harbour,"keep.ships"),File.ReadAllLines(Path.Combine(ships,"kept.txt")).Where(l=>!l.StartsWith("crc32-liar")).ToArray());
            using(TrioPaths.StandIn(store,Path.Combine(scratch,"fields"))) {
                string child=Path.GetFullPath("tests/native/checksum.trio");
                var before=Harvester.Evaluate(child);
                Check(before.Held==0 && before.Strip.Contains("Mother holds no [crc-room]"),"before define: ship confessed, Mother holds no [crc-room]");

                string refusal;
                Check(MotherScope.Install(Path.GetFullPath("tests/native/mother-room-4096.trio"),out refusal)!=null && MotherScope.Generation==1,"define 4096-byte environment: generation 1");
                var held=Harvester.Evaluate(child);
                Check(held.Held==1 && held.Unheld==0,"child field holds [checksum] through [mother.crc-room] and [harbour.crc32-le]");
                Check(held.Strip.Contains("[checksum] = 2639f4cb in 4096 bytes"),"result is the module's real output, little-endian CBF43926");

                Check(MotherScope.Install(Path.GetFullPath("tests/native/mother-with-display.trio"),out refusal)==null && refusal.Contains("no displays") && MotherScope.Generation==1,"display in Mother refused by name; previous definitions kept");
                Check(Harvester.Evaluate(child).Held==1,"still held after the refused candidate");

                Check(MotherScope.Install(Path.GetFullPath("tests/native/mother-room-8.trio"),out refusal)!=null && MotherScope.Generation==2,"redefine to 8 bytes: generation 2, child field unchanged");
                var small=Harvester.Evaluate(child);
                Check(small.Held==0 && small.Strip.Contains("insufficient scratch grant"),"8-byte grant refused before module entry");
                Check(NativeInstance.LiveRegions==0,"refusal held no memory");
                MotherScope.Install(Path.GetFullPath("tests/native/mother-room-4096.trio"),out refusal);

                string tmp=Path.Combine(scratch,"f");Directory.CreateDirectory(tmp);
                var be=Harvester.Evaluate(Field(tmp,"be.trio","field: be\n\nthere: inside [mother.crc-room]\nthat: \"123456789\", through [harbour.crc32-be]\nresult: [sum]\n"));
                Check(be.Held==1 && be.Strip.Contains("[sum] = cbf43926"),"[harbour.crc32-be] gives the other byte order, no rebuild");
                var unnamed=Harvester.Evaluate(Field(tmp,"u.trio","field: u\n\nthere: inside [mother.crc-room]\nthat: \"1\", through [harbour.crc32-liar]\nresult: [x]\n"));
                Check(unnamed.Held==0 && unnamed.Strip.Contains("the Keep names no ship [harbour.crc32-liar]"),"ship not admitted by the Keep is refused");
                var named=Harvester.Evaluate(Field(tmp,"n.trio","field: n\n\nthere: inside [mother.crc-room]\nthat: [clip], through [harbour.crc32-le]\nresult: [x]\n"));
                Check(named.Held==0 && named.Strip.Contains("its material [clip] names no clip in this field"),"[name] through a ship with no clip of that name in the field is refused before entry");
                var local=Harvester.Evaluate(Field(tmp,"l.trio","field: l\n\nthere: the harbour\nthat: an environment with 4096 bytes of working memory\nresult: [room]\n"));
                Check(local.Held==0 && local.Strip.Contains("environments are defined in Mother"),"local environment refused: environments are defined in Mother");
                var nomother=Harvester.Evaluate(Field(tmp,"m.trio","field: m\n\nthere: inside [crc-room]\nthat: \"1\", through [harbour.crc32-le]\nresult: [x]\n"));
                Check(nomother.Held==0 && nomother.Strip.Contains("inside [mother.name]"),"unqualified place: no fallback from local to Mother");
                Check(MotherScope.Install(Field(tmp,"r.trio","field: r\n\nthere: the harbour\nthat: an environment with 16 bytes of working memory\nresult: [harbour.room]\n"),out refusal)==null && refusal.Contains("reserved"),"reserved harbour./mother. names refused in definitions");
                string keep=Path.Combine(harbour,"keep.ships");
                File.WriteAllText(keep,File.ReadAllText(keep).Replace("crc32-le d","crc32-le e"));
                var changed=Harvester.Evaluate(child);
                Check(changed.Held==0 && changed.Strip.Contains("hash differs from kept cargo"),"Keep hash differs from docked cargo: refused");
            }
            Directory.Delete(scratch,true);
            Console.WriteLine("Harbour Windows proof: "+passed+" checks passed.");
            return 0;
        } catch(Exception e) {Console.WriteLine(e.Message);Console.WriteLine("Harbour Windows proof failed after "+passed+" checks.");return 1;}
    }
}
