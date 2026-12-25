// Issue #19: read-only files in an install HP1Setup made from a read-only source (1.2.2 and older). The engine's one-time
// repair (hpengine/packaging/InstallRoot.cs RepairReadOnlyOnce, called at a windowed game start) and the removal of such an
// install. .NET maps FileAttributes.ReadOnly to the write bits on Unix, so this runs on every system.
using HPEngine.Launcher;
using HPEngine.Packaging;

static partial class T
{
    static void ReadOnlyInstall()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "hp1-readonly-test-" + Guid.NewGuid().ToString("N"));
        bool RO(string p) => (File.GetAttributes(p) & FileAttributes.ReadOnly) != 0;
        string Put(string rel, bool readOnly)
        {
            string p = Path.Combine(tmp, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, rel);
            if (readOnly) File.SetAttributes(p, File.GetAttributes(p) | FileAttributes.ReadOnly);
            return p;
        }
        try
        {
            // HP2 as the launcher lays it out: <HP2Data>/game (HP1Setup's, with its marker), <HP2Data>/Save, <HP2Data>/HPEngineData.
            Put("HP2Data/game/.hp1-installed", false);
            string thumb = Put("HP2Data/game/System/Thumbnails/Default.bmp", true), map = Put("HP2Data/game/Maps/Adv1Willow.unr", true);
            string slot = Put("HP2Data/Save/Slot1/Save0.bmp", true);
            // A mod folder linked into Mods/: never followed, its read-only file stays.
            string modSrc = Put("modsrc/System/Mod.u", true);
            Directory.CreateDirectory(Path.Combine(tmp, "HP2Data/game/Mods"));
            if (CanLink) Directory.CreateSymbolicLink(Path.Combine(tmp, "HP2Data/game/Mods/m"), Path.Combine(tmp, "modsrc"));
            else Console.WriteLine("note: Windows without the symbolic link privilege: the linked mod is not made in this run");
            // A game folder HPEngine was unpacked into (no marker): not HPEngine's, left as it is.
            string foreign = Put("orig/System/Engine.dll", true);
            string data = Path.Combine(tmp, "HP2Data", "HPEngineData"); Directory.CreateDirectory(data);
            Check("readonly: the platform keeps a ReadOnly attribute", RO(thumb) && RO(slot));

            int n = InstallRoot.RepairReadOnlyOnce(Path.Combine(tmp, "HP2Data/game"), data, Path.Combine(tmp, "HP2Data/Save"));
            Eq("readonly: repair made the install's and the save dir's files writable", 3, n);
            Check("readonly: thumbnail, map and Save0.bmp writable", !RO(thumb) && !RO(map) && !RO(slot));
            Check("readonly: a linked mod is not followed", RO(modSrc));
            Check("readonly: the stamp is written", File.Exists(Path.Combine(data, InstallRoot.ReadOnlyRepairStamp)));
            File.SetAttributes(map, File.GetAttributes(map) | FileAttributes.ReadOnly);
            Eq("readonly: once only (the stamp)", -1, InstallRoot.RepairReadOnlyOnce(Path.Combine(tmp, "HP2Data/game"), data, null));
            Check("readonly: nothing touched on the second start", RO(map));

            string odata = Path.Combine(tmp, "orig", "HPEngineData"); Directory.CreateDirectory(odata);
            Eq("readonly: a folder HP1Setup did not make is not touched", 0, InstallRoot.RepairReadOnlyOnce(Path.Combine(tmp, "orig"), odata, null));
            Check("readonly: its file stays read-only", RO(foreign));
            fired.Add("readonly:repair");

            // Removal of an install with read-only files (Windows refuses File.Delete on them): everything but the kept folders goes.
            GameRemoval.Remove(Path.Combine(tmp, "HP2Data/game"), false);
            Check("readonly: removal deletes read-only files", !File.Exists(map) && Directory.Exists(Path.Combine(tmp, "HP2Data/game/Mods")) && RO(modSrc));
            fired.Add("readonly:remove");
        }
        finally
        {
            if (Directory.Exists(tmp))
            {
                foreach (string f in Directory.GetFiles(tmp, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                    File.SetAttributes(f, FileAttributes.Normal);
                GameRemoval.Walk(tmp, false);
            }
        }
    }
}
