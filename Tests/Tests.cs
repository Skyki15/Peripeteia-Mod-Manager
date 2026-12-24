using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using Mono.Cecil;

namespace PeripeteiaModManager.Tests
{
    /// <summary>Every test gets its own made-up game folder. Nothing here touches the real game or the Recycle Bin.</summary>
    static class Tests
    {
        static string root;         // everything the tests write
        static string dir;          // the current test's folder
        static Game game;
        static int failed;

        static int Main(string[] args)
        {
            if (AppDomain.CurrentDomain.FriendlyName == "Peripeteia.exe")     // a test uses a copy of this program as the game
            {
                File.WriteAllText("started.txt", Environment.CurrentDirectory);
                System.Threading.Thread.Sleep(20000);
                return 0;
            }
            if (AppDomain.CurrentDomain.FriendlyName == "winebrowser.exe")    // and another one as the program that hands addresses to Linux
            {
                File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "opened.txt"), string.Join("|", args));
                return 0;
            }
            root = Path.Combine(Path.GetTempPath(), "pmm-tests" + string.Concat(args));      // so that several can run at the same time
            if (Directory.Exists(root)) FileSwap.DeleteFolder(root);
            Store.Open(Path.Combine(root, "data"));
            Linux.Here = false;         // even when the tests themselves run in Wine, see OnLinux
            Trash.Put = path => { if (Directory.Exists(path)) Directory.Delete(path, true); else File.Delete(path); };

            var tests = typeof(Tests).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                .Where(m => m.Name.StartsWith("Test_") && (args.Length == 0 || m.Name.IndexOf(args[0], StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            foreach (var test in tests)
            {
                dir = Path.Combine(root, test.Name.Substring(5));
                game = new Game(Path.Combine(dir, "Peripeteia"));
                Write("Peripeteia/Peripeteia.exe", "game");
                try { test.Invoke(null, null); Console.WriteLine("ok    " + test.Name.Substring(5)); }
                catch (System.Reflection.TargetInvocationException e)
                {
                    failed++;
                    Console.WriteLine($"FAIL  {test.Name.Substring(5)}: {e.InnerException.Message}\n{string.Join("\n", e.InnerException.StackTrace.Split('\n').Take(4))}");
                }
            }
            Console.WriteLine($"{tests.Count - failed} of {tests.Count} passed");
            return failed;
        }

        // ---------------------------------------------------------------- helpers

        static string At(string relative) => Path.Combine(dir, relative.Replace('/', '\\'));
        static string InGame(string relative) => At("Peripeteia/" + relative);

        static void Write(string relative, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At(relative)));
            File.WriteAllText(At(relative), text);
        }

        /// <summary>A DLL that says it is this mod.</summary>
        static void Plugin(string relative, string guid, string version, string name = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At(relative)));
            using (var assembly = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition(Path.GetFileNameWithoutExtension(relative), new Version(1, 0)), "main", ModuleKind.Dll))
            {
                var module = assembly.MainModule;
                var core = new AssemblyNameReference("BepInEx.Core", new Version(6, 0));
                module.AssemblyReferences.Add(core);
                var constructor = new MethodReference(".ctor", module.TypeSystem.Void, new TypeReference("BepInEx", "BepInPlugin", module, core)) { HasThis = true };
                var attribute = new CustomAttribute(constructor);
                foreach (var text in new[] { guid, name ?? guid, version })
                {
                    constructor.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
                    attribute.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, text));
                }
                var type = new TypeDefinition("Mod", "Plugin", TypeAttributes.Public | TypeAttributes.Class, module.TypeSystem.Object);
                type.CustomAttributes.Add(attribute);
                module.Types.Add(type);
                assembly.Write(At(relative));
            }
        }

        static void Loader(string folder = "Peripeteia/", string dll = "BepInEx.Unity.IL2CPP.dll")
        {
            Write(folder + "BepInEx/core/" + dll, "core");
            Write(folder + "BepInEx/core/BepInEx.Core.dll", "core");
            Write(folder + "winhttp.dll", "doorstop");
            Write(folder + "doorstop_config.ini", "ini");
            Write(folder + "dotnet/coreclr.dll", "dotnet");
        }

        /// <summary>Zips a folder of the test.</summary>
        static string Zip(string folder, Func<string, string> rename = null)
        {
            var file = At(folder + ".zip");
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
                foreach (var f in Directory.GetFiles(At(folder), "*", SearchOption.AllDirectories))
                {
                    var name = f.Substring(At(folder).Length + 1).Replace('\\', '/');
                    zip.CreateEntryFromFile(f, rename == null ? name : rename(name));
                }
            return file;
        }

        static string Install(string file)
        {
            using (var package = Package.Open(file)) return package.Install(game);
        }

        static void Is(bool ok, string what) { if (!ok) throw new Exception(what); }

        static void Same(string expected, string actual)
        {
            if (expected != actual) throw new Exception($"expected \"{expected}\", got \"{actual}\"");
        }

        static void Fails(Action action, string part)
        {
            try { action(); }
            catch (UserError e)
            {
                if (e.Message.IndexOf(part, StringComparison.OrdinalIgnoreCase) < 0) throw new Exception($"other message: {e.Message}");
                return;
            }
            throw new Exception($"should have been refused ({part})");
        }

        static string Files(string relative = "") => !Directory.Exists(InGame(relative)) ? "" : string.Join(" ",
            Directory.GetFiles(InGame(relative), "*", SearchOption.AllDirectories).Select(f => f.Substring(InGame(relative).TrimEnd('\\').Length + 1).Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal));

        static string Installed() => string.Join(", ", Mod.In(game).OrderBy(m => m.Main.Guid).ThenBy(m => m.Relative)
            .Select(m => $"{m.Main.Guid} {m.Main.Version} {(m.On ? "on" : "off")}"));

        // ---------------------------------------------------------------- installing

        static void Test_Install_usual_zip()
        {
            Loader();
            Plugin("new/BepInEx/plugins/Slide/Slide.dll", "a.slide", "1.0.0", "Slide");
            Write("new/BepInEx/plugins/Slide/slide.wav", "sound");
            Write("new/Slide-README.txt", "read me");
            Same("Slide 1.0.0 is installed.", Install(Zip("new")));
            Same("Slide/Slide-README.txt Slide/Slide.dll Slide/slide.wav", Files("BepInEx/plugins"));
            Same("a.slide 1.0.0 on", Installed());
            Is(!Directory.Exists(InGame("BepInEx/mod-manager-undo")), "undo folder left behind");
            Is(!File.Exists(InGame("Slide-README.txt")), "readme in the game folder");
        }

        static void Test_Install_other_layouts()
        {
            Plugin("a/My mod v2/BepInEx/plugins/A/A.dll", "a", "1");
            Write("a/My mod v2/readme.md", "x");
            Write("a/top.txt", "x");
            Install(Zip("a"));
            Plugin("b/plugins/B/B.dll", "b", "1");
            Write("b/README.md", "x");
            Install(Zip("b"));
            Plugin("c/Mod C 1.0/C.dll", "c", "1");
            Write("c/Mod C 1.0/data/x.txt", "x");
            Install(Zip("c"));
            Plugin("d/D.dll", "d", "1");
            Write("d/data/x.txt", "x");
            Install(Zip("d"));
            Plugin("e/BepInEx/plugins/E.dll", "e", "1");
            Write("e/README.txt", "x");
            Install(Zip("e"));
            Plugin("f/BepInEx/plugins/F/F.dll", "f", "1");
            Install(Zip("f", n => n.Replace('/', '\\')));       // made by an old Windows tool
            Plugin("g/bepinex/Plugins/G/G.dll", "g", "1");
            Install(Zip("g"));
            Same("A/A.dll A/readme.md A/top.txt B/B.dll B/README.md C/C.dll C/data/x.txt D/D.dll D/data/x.txt E.dll F/F.dll G/G.dll", Files("BepInEx/plugins"));
        }

        static void Test_Install_unpacked_folder()
        {
            Plugin("My mod/BepInEx/plugins/A/A.dll", "a", "1");
            Install(At("My mod"));
            Same("A/A.dll", Files("BepInEx/plugins"));
            Is(File.Exists(At("My mod/BepInEx/plugins/A/A.dll")), "the dropped folder must stay as it is");
        }

        static void Test_Install_7z()
        {
            Plugin("new/BepInEx/plugins/A/A.dll", "a", "1");
            var tar = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "tar.exe"),
                $"-a -cf \"{At("new.7z")}\" -C \"{At("new")}\" BepInEx") { UseShellExecute = false });
            tar.WaitForExit();
            Install(At("new.7z"));
            Same("A/A.dll", Files("BepInEx/plugins"));
            Write("bad.rar", "not a rar");
            Fails(() => Install(At("bad.rar")), "7-Zip or WinRAR");
            OnLinux(() => Fails(() => Install(At("new.7z")), "files on Linux"));
        }

        static void Test_Install_two_mods_in_one_file()
        {
            Plugin("new/BepInEx/plugins/A/A.dll", "a", "1");
            Plugin("new/BepInEx/plugins/B/B.dll", "b", "2");
            Write("new/README.txt", "x");
            Same("a 1 is installed. b 2 is installed.", Install(Zip("new")));
            Same("A/A.dll B/B.dll", Files("BepInEx/plugins"));
        }

        static void Test_Refuse()
        {
            Loader();
            Plugin("source/Slide/bin/Release/Slide.dll", "a", "1");
            Write("source/Slide/Slide.csproj", "x");
            Fails(() => Install(Zip("source")), "source code");
            Plugin("versions/Light/BepInEx/plugins/A/A.dll", "a", "1");
            Plugin("versions/Heavy/BepInEx/plugins/A/A.dll", "a", "1");
            Fails(() => Install(Zip("versions")), "several versions");
            Plugin("versions2/Light/A.dll", "a", "1");
            Plugin("versions2/Heavy/A.dll", "a", "1");
            Fails(() => Install(Zip("versions2")), "several versions");
            Plugin("data/BepInEx/plugins/A/A.dll", "a", "1");
            Write("data/Peripeteia_Data/level1", "x");
            Fails(() => Install(Zip("data")), "change the game itself");
            Plugin("root/BepInEx/plugins/A/A.dll", "a", "1");
            Write("root/version.dll", "x");
            Fails(() => Install(Zip("root")), "change the game itself");
            Plugin("patcher/BepInEx/plugins/A/A.dll", "a", "1");
            Write("patcher/BepInEx/patchers/P.dll", "x");
            Fails(() => Install(Zip("patcher")), "BepInEx\\patchers");
            Write("nothing/picture.png", "x");
            Fails(() => Install(Zip("nothing")), "no mod in this file");
            Write("fake.zip", "this is not a zip");
            Fails(() => Install(At("fake.zip")), "damaged");
            Plugin("escape/x.dll", "a", "1");
            Fails(() => Install(Zip("escape", n => "../../../" + n)), "malware");
            Fails(() => Install(Zip("escape2".Also(_ => Plugin("escape2/x.dll", "a", "1")), n => "C:/pmm-evil/" + n)), "malware");
            Same("", Files("BepInEx/plugins"));
            Is(!Directory.Exists(Path.Combine(Store.Folder, "Work")) || !Directory.EnumerateFileSystemEntries(Path.Combine(Store.Folder, "Work")).Any(), "work folder left behind");
        }

        // ---------------------------------------------------------------- updating

        static void Test_Update_keeps_the_players_files()
        {
            Plugin("Peripeteia/BepInEx/plugins/Slide/Slide.dll", "a", "1.0");
            Write("Peripeteia/BepInEx/plugins/Slide/Skins/mine.png", "mine");
            Write("Peripeteia/BepInEx/config/a.cfg", "my settings");
            Plugin("new/BepInEx/plugins/Slide/Slide.dll", "a", "1.1");
            Write("new/BepInEx/config/a.cfg", "default settings");
            Write("new/BepInEx/config/new.cfg", "new");
            Same("a 1.1 is installed (it was 1.0).", Install(Zip("new")));
            Same("a 1.1 on", Installed());
            Same("mine", File.ReadAllText(InGame("BepInEx/plugins/Slide/Skins/mine.png")));
            Same("my settings", File.ReadAllText(InGame("BepInEx/config/a.cfg")));
            Same("new", File.ReadAllText(InGame("BepInEx/config/new.cfg")));
        }

        static void Test_Update_while_switched_off()
        {
            Plugin("Peripeteia/BepInEx/plugins-off/Slide/Slide.dll", "a", "1.0");
            Plugin("new/BepInEx/plugins/Slide/Slide.dll", "a", "1.1");
            Same("a 1.1 is installed (it was 1.0), still switched off.", Install(Zip("new")));
            Same("a 1.1 off", Installed());
        }

        static void Test_Update_in_another_place()
        {
            Plugin("Peripeteia/BepInEx/plugins/Slide.dll", "a", "1.0");             // loose, now a folder
            Plugin("Peripeteia/BepInEx/plugins/My own name/Old.dll", "b", "1.0");   // renamed by the player and the author
            Plugin("Peripeteia/BepInEx/plugins/C/C.dll", "c", "1.0");               // a folder, now loose
            Plugin("new/BepInEx/plugins/Slide/Slide.dll", "a", "1.1");
            Plugin("new/BepInEx/plugins/B/B.dll", "b", "1.1");
            Plugin("new/BepInEx/plugins/C.dll", "c", "1.1");
            Install(Zip("new"));
            Same("a 1.1 on, b 1.1 on, c 1.1 on", Installed());
            Same("C/C.dll My own name/B.dll Slide/Slide.dll", Files("BepInEx/plugins"));
        }

        static void Test_Update_prefers_the_copy_that_is_on()
        {
            Plugin("Peripeteia/BepInEx/plugins/W/W.dll", "w", "1.0");
            Plugin("Peripeteia/BepInEx/plugins-off/in-use/W-0.1.dll", "w", "0.1");
            Plugin("Peripeteia/BepInEx/plugins-off/in-use/W-0.2.dll", "w", "0.2");
            Plugin("new/BepInEx/plugins/W/W.dll", "w", "1.1");
            Install(Zip("new"));
            Same("w 0.2 off, w 1.1 on", Installed());
            Same("in-use/W-0.1.dll in-use/W-0.2.dll", Files("BepInEx/plugins-off"));
        }

        static void Test_Failed_update_changes_nothing()
        {
            Loader();
            Plugin("Peripeteia/BepInEx/plugins/Slide/Slide.dll", "a", "1.0");
            Write("Peripeteia/BepInEx/plugins/Slide/a.txt", "old a");
            Write("Peripeteia/BepInEx/plugins/Slide/z.txt", "old z");
            File.SetAttributes(InGame("BepInEx/plugins/Slide/a.txt"), FileAttributes.ReadOnly);
            Plugin("new/BepInEx/plugins/Slide/Slide.dll", "a", "1.1");
            Write("new/BepInEx/plugins/Slide/a.txt", "new a");
            Write("new/BepInEx/plugins/Slide/b/c/new.txt", "new");
            Write("new/BepInEx/plugins/Slide/z.txt", "new z");
            var before = Files();
            using (File.Open(InGame("BepInEx/plugins/Slide/z.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                bool threw = false;
                try { Install(Zip("new")); } catch (IOException) { threw = true; }
                Is(threw, "a locked file should make it fail");
            }
            Same(before, Files());
            Same("a 1.0 on", Installed());
            Same("old a", File.ReadAllText(InGame("BepInEx/plugins/Slide/a.txt")));
            Is(!Directory.Exists(InGame("BepInEx/plugins/Slide/b")), "new folder left behind");
            Is(!Directory.Exists(InGame("BepInEx/mod-manager-undo")), "undo folder left behind");
            Install(At("new.zip"));     // and now that nothing is locked
            Same("a 1.1 on", Installed());
            Same("new a", File.ReadAllText(InGame("BepInEx/plugins/Slide/a.txt")));
        }

        static void Test_Files_for_another_mod()
        {
            Plugin("Peripeteia/BepInEx/plugins/Wardrobe/Wardrobe.dll", "a", "1.0");
            Plugin("Peripeteia/BepInEx/plugins-off/Guns/Guns.dll", "b", "1.0");
            Write("new/BepInEx/plugins/Wardrobe/Skins/Red/red.png", "red");
            Write("new/BepInEx/plugins/Guns/ak.txt", "ak");
            Same("New files for Guns, Wardrobe are installed.", Install(Zip("new")));
            Same("Wardrobe/Skins/Red/red.png Wardrobe/Wardrobe.dll", Files("BepInEx/plugins"));
            Same("Guns/Guns.dll Guns/ak.txt", Files("BepInEx/plugins-off"));
        }

        // ---------------------------------------------------------------- skins

        const string InSkins = "Peripeteia/BepInEx/plugins/MariesWardrobe/Skins/";

        static void Wardrobe(string place = "plugins/MariesWardrobe/") => Plugin("Peripeteia/BepInEx/" + place + "MariesWardrobe.dll", Skin.Wardrobe, "1.0.7", "Marie's Wardrobe");

        static void MakeSkin(string folder, string name, string model = "model.glb", string text = null)
        {
            Write(folder + "/skin.txt", $"# Marie's Wardrobe skin\n# name = in the skin menu\nname = {name}\nbase = Sneaky\nauthor =\n");
            Write(folder + "/" + model, text ?? "model of " + name);
        }

        static string Skins() => string.Join(", ", Skin.In(Skin.Home(game, Mod.In(game))).Select(s => Path.GetFileName(s.Folder) + (s.Name == Path.GetFileName(s.Folder) ? "" : $" ({s.Name})")));

        static void Test_Skins_pack()
        {
            Wardrobe();
            Write("Peripeteia/BepInEx/plugins/MariesWardrobe/Templates/Sneaky/skin.txt", "base = Sneaky");
            MakeSkin("new/Black beret", "Black beret");
            MakeSkin("new/Red Polish beret", "Polish beret", "Marie_polish_beret.glb");
            Write("new/How to use.txt", "x");
            Write("new/preview.png", "x");
            using (var package = Package.Open(Zip("new")))
                Same("0 mods, adds to 0, 2 skins", $"{package.Mods.Count} mods, adds to {package.AddsTo.Count}, {package.Skins.Count} skins");
            Same("2 skins are installed. Press L in the game for the skin menu.", Install(At("new.zip")));
            Same("Black beret, Red Polish beret (Polish beret)", Skins());
            Same("MariesWardrobe.dll Skins/Black beret/model.glb Skins/Black beret/skin.txt Skins/Red Polish beret/Marie_polish_beret.glb Skins/Red Polish beret/skin.txt Templates/Sneaky/skin.txt", Files("BepInEx/plugins/MariesWardrobe"));
            Same("You already have these 2 skins. Press L in the game for the skin menu.", Install(At("new.zip")));
            Is(!Directory.Exists(InGame("BepInEx/mod-manager-undo")), "undo folder left behind");

            MakeSkin("one/Blue", "Blue");
            Same("The skin Blue is installed. Press L in the game for the skin menu.", Install(Zip("one")));
            Same("You already have the skin Blue. Press L in the game for the skin menu.", Install(At("one.zip")));
            MakeSkin("more/Blue", "Blue");
            MakeSkin("more/Green", "Green");
            Same("1 skin is installed. You already had the other 1. Press L in the game for the skin menu.", Install(Zip("more")));

            Skin.In(InGame("BepInEx/plugins/MariesWardrobe/Skins")).Single(s => s.Name == "Polish beret").Remove();
            Same("Black beret, Blue, Green", Skins());
        }

        static void Test_Skins_in_other_layouts()
        {
            Wardrobe();
            MakeSkin("a/My pack 1.2/Skins/A", "A");
            Write("a/My pack 1.2/readme.txt", "x");
            Install(Zip("a"));
            MakeSkin("b/BepInEx/plugins/MariesWardrobe/Skins/B", "B");
            Write("b/BepInEx/plugins/MariesWardrobe/Skins/README.txt", "x");
            Write("b/BepInEx/plugins/MariesWardrobe/Skins/B/desktop.ini", "x");
            using (var package = Package.Open(Zip("b"))) Same("0", package.AddsTo.Count.ToString());       // so there is nothing to ask
            Install(At("b.zip"));
            MakeSkin("c", "C: the \"best\"");                                                               // no folder in the zip
            Install(Zip("c"));
            MakeSkin("My own folder", "D");                                                                 // unpacked by the player
            Install(At("My own folder"));
            Write("e/E/SKIN.TXT", "NAME=E\nBase=Maid\nAuthor = Somebody");
            Write("e/E/textures/coat.PNG", "x");
            Write("e/E/work.blend", "x");
            Install(Zip("e", n => n.Replace('/', '\\')));
            MakeSkin("f/Red/Beret", "Red beret");                                                           // the same folder name twice
            MakeSkin("f/Blue/Beret", "Blue beret");
            Same("2 skins are installed. Press L in the game for the skin menu.", Install(Zip("f")));
            Same("You already have these 2 skins. Press L in the game for the skin menu.", Install(At("f.zip")));
            Same("A, B, Beret (Blue beret), Beret 2 (Red beret), C_ the _best_ (C: the \"best\"), E, My own folder (D)", Skins());
            Same("SKIN.TXT textures/coat.PNG", Files("BepInEx/plugins/MariesWardrobe/Skins/E"));
            Same("Somebody", Skin.In(InGame("BepInEx/plugins/MariesWardrobe/Skins")).Single(s => s.Name == "E").Author);
            Same("A/model.glb A/skin.txt B/model.glb B/skin.txt", string.Join(" ", Files("BepInEx/plugins/MariesWardrobe/Skins").Split(' ').Take(4)));
        }

        static void Test_Skins_and_where_the_wardrobe_is()
        {
            MakeSkin("new/Red", "Red");
            Same("The skin Red is installed. But Marie's Wardrobe is missing.", Install(Zip("new")));
            Same("Red", Skins());
            Plugin("mod/BepInEx/plugins/MariesWardrobe/MariesWardrobe.dll", Skin.Wardrobe, "1.0.7", "Marie's Wardrobe");
            MakeSkin("mod/BepInEx/plugins/MariesWardrobe/Skins/Example", "Example");
            Same("Marie's Wardrobe 1.0.7 is installed. The skin Example is installed. Press L in the game for the skin menu.", Install(Zip("mod")));
            Same("Example, Red", Skins());

            Mod.In(game).Single().Switch(game, false);
            Same("Example, Red", Skins());
            MakeSkin("new2/Blue", "Blue");
            Same("The skin Blue is installed. But Marie's Wardrobe is switched off.", Install(Zip("new2")));
            Same("", Files("BepInEx/plugins"));
            Mod.In(game).Single().Switch(game, true);
            Same("Blue, Example, Red", Skins());

            FileSwap.DeleteFolder(InGame("BepInEx/plugins"));
            Wardrobe("plugins/");               // the DLL lies loose, so the mod looks next to it
            Install(At("new.zip"));
            Same("MariesWardrobe.dll Skins/Red/model.glb Skins/Red/skin.txt", Files("BepInEx/plugins"));
        }

        static void Test_Skins_updated()
        {
            Wardrobe();
            MakeSkin(InSkins + "Red", "Red", "a-red-v1.glb", "old");
            Write(InSkins + "Red/mine.png", "the player's own");
            MakeSkin(InSkins + "Beret", "Somebody else's");
            Directory.CreateDirectory(At(InSkins + "Empty"));
            MakeSkin("new/Red", "Red", "red-v2.glb", "new");
            MakeSkin("new/Beret", "Beret");
            MakeSkin("new/Empty", "Empty");
            Same("3 skins are installed. Press L in the game for the skin menu.", Install(Zip("new")));
            Same("Beret (Somebody else's), Beret 2 (Beret), Empty, Red", Skins());
            Same("mine.png red-v2.glb skin.txt", Files("BepInEx/plugins/MariesWardrobe/Skins/Red"));       // the old model would be shown instead of the new one
            Same("You already have these 3 skins. Press L in the game for the skin menu.", Install(At("new.zip")));

            MakeSkin("newer/Red", "Red", "red-v3.glb", "newest");
            MakeSkin("newer/Empty", "Empty", "model.glb", "changed");
            var before = Files();
            using (File.Open(At(InSkins + "Red/skin.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                bool threw = false;
                try { Install(Zip("newer")); } catch (IOException) { threw = true; }
                Is(threw, "a locked file should make it fail");
            }
            Same(before, Files());
            Same("model of Empty", File.ReadAllText(At(InSkins + "Empty/model.glb")));
            Same("2 skins are installed. Press L in the game for the skin menu.", Install(At("newer.zip")));
            Same("mine.png red-v3.glb skin.txt", Files("BepInEx/plugins/MariesWardrobe/Skins/Red"));
        }

        static void Test_Skins_are_no_way_around_the_questions()
        {
            Wardrobe();
            MakeSkin("a/Red", "Red");
            Plugin("a/Red/evil.dll", "evil", "1");
            using (var package = Package.Open(Zip("a"))) Same("evil", string.Join(" ", package.Mods.Select(m => m.Main.Guid)));      // unknown, so the player is asked
            MakeSkin("b/BepInEx/plugins/MariesWardrobe/Skins/Blue", "Blue");
            Write("b/BepInEx/plugins/MariesWardrobe/Skins/Blue/library.dll", "x");
            Write("b/BepInEx/plugins/MariesWardrobe/Skins/Blue/run.exe", "x");
            using (var package = Package.Open(Zip("b"))) Same("MariesWardrobe", string.Join(" ", package.AddsTo));
            MakeSkin("c/Green", "Green");
            Write("c/Green/library.dll", "x");
            Write("c/Green/run.bat", "x");
            Install(Zip("c"));
            Same("model.glb skin.txt", Files("BepInEx/plugins/MariesWardrobe/Skins/Green"));

            Write("d/Red/skin.txt", "name = Red");      // without a base outfit it isn't one
            Write("d/Red/a.png", "x");
            Fails(() => Install(Zip("d")), "no mod in this file");
            Write("e/MariesWardrobe/Templates/Sneaky/skin.txt", "name = Sneaky\nbase = Sneaky");
            Fails(() => Install(Zip("e")), "no mod in this file");
            Same("Green", Skins());
        }

        // ---------------------------------------------------------------- BepInEx

        static void Test_BepInEx()
        {
            Is(game.CheckLoader() == PeripeteiaModManager.Loader.Missing, "missing");
            Loader("bep/");
            Write("bep/changelog.txt", "x");
            Install(Zip("bep"));
            Same("BepInEx/core/BepInEx.Core.dll BepInEx/core/BepInEx.Unity.IL2CPP.dll Peripeteia.exe changelog.txt doorstop_config.ini dotnet/coreclr.dll winhttp.dll", Files());
            Is(game.CheckLoader() == PeripeteiaModManager.Loader.NeverStarted, "never started");
            Write("Peripeteia/BepInEx/interop/Assembly-CSharp.dll", "x");
            Is(game.CheckLoader() == PeripeteiaModManager.Loader.Ready, "ready");
            File.Delete(InGame("winhttp.dll"));
            Is(game.CheckLoader() == PeripeteiaModManager.Loader.Missing, "winhttp.dll gone");
        }

        static void Test_BepInEx_wrong_kind()
        {
            Loader("bep5/", "BepInEx.dll");
            Fails(() => Install(Zip("bep5")), "other games");
            Loader("Peripeteia/", "BepInEx.Unity.Mono.dll");
            Is(game.CheckLoader() == PeripeteiaModManager.Loader.Wrong, "wrong");
            Loader("bep/");
            Install(Zip("bep"));
            Same("BepInEx.Core.dll BepInEx.Unity.IL2CPP.dll", Files("BepInEx/core"));
        }

        static void Test_Mod_that_brings_BepInEx_along()
        {
            Loader("new/");
            Write("new/BepInEx/core/BepInEx.Core.dll", "other version");
            Plugin("new/BepInEx/plugins/A/A.dll", "a", "1");
            Zip("new");
            Is(Install(At("new.zip")).Contains("BepInEx is installed"), "should install BepInEx too");
            Same("a 1 on", Installed());
            Write("Peripeteia/BepInEx/core/BepInEx.Core.dll", "the player's version");
            Same("a 1 is installed.", Install(At("new.zip")));
            Same("the player's version", File.ReadAllText(InGame("BepInEx/core/BepInEx.Core.dll")));
        }

        // ---------------------------------------------------------------- on, off, remove

        static void Test_Switch_and_remove()
        {
            Plugin("Peripeteia/BepInEx/plugins/Slide/Slide.dll", "a", "1.0");
            Write("Peripeteia/BepInEx/plugins/Slide/data/x.txt", "x");
            Plugin("Peripeteia/BepInEx/plugins/Loose.dll", "b", "1.0");
            Plugin("Peripeteia/BepInEx/plugins/Author/Deep/Deep.dll", "c", "1.0");
            Plugin("Peripeteia/BepInEx/plugins/Author/Other/Other.dll", "d", "1.0");
            Same("a 1.0 on, b 1.0 on, c 1.0 on, d 1.0 on", Installed());
            foreach (var mod in Mod.In(game).Where(m => !m.Has("d"))) mod.Switch(game, false);
            Same("a 1.0 off, b 1.0 off, c 1.0 off, d 1.0 on", Installed());
            Same("Author/Deep/Deep.dll Loose.dll Slide/Slide.dll Slide/data/x.txt", Files("BepInEx/plugins-off"));
            foreach (var mod in Mod.In(game)) mod.Switch(game, true);
            Same("a 1.0 on, b 1.0 on, c 1.0 on, d 1.0 on", Installed());
            foreach (var mod in Mod.In(game).Where(m => !m.Has("d"))) mod.Remove(game);
            Same("Author/Other/Other.dll", Files("BepInEx/plugins"));
        }

        static void Test_Switch_conflicts()
        {
            Plugin("Peripeteia/BepInEx/plugins/A/A.dll", "a", "1.0");
            Plugin("Peripeteia/BepInEx/plugins-off/A old/A.dll", "a", "0.9");
            Plugin("Peripeteia/BepInEx/plugins-off/A/Other.dll", "other", "1.0");
            Fails(() => Mod.In(game).Single(m => m.Relative == "A old").Switch(game, true), "already on");
            Fails(() => Mod.In(game).Single(m => m.On).Switch(game, false), "already something called");
            Same("a 1.0 on, a 0.9 off, other 1.0 off", Installed());
        }

        static void Test_What_starts_the_game()
        {
            Same(InGame("Peripeteia.exe"), game.Starter);

            var steam = new Game(At("library/steamapps/common/Peripeteia"));
            Same(At("library/steamapps/common/Peripeteia/Peripeteia.exe"), steam.Starter);      // Steam doesn't know it any more
            Write("library/steamapps/appmanifest_1437760.acf", "\"AppState\"\n{\n\t\"appid\"\t\t\"1437760\"\n\t\"installdir\"\t\t\"Peripeteia\"\n}\n");
            Same("steam://rungameid/1437760", steam.Starter);
            Same("steam://rungameid/1437760", new Game(At("library/steamapps/common/peripeteia/")).Starter);
            Same(At("library/steamapps/common/Peripeteia old/Peripeteia.exe"), new Game(At("library/steamapps/common/Peripeteia old")).Starter);
            Same(@"D:\Peripeteia.exe", new Game(@"D:\").Starter);
        }

        static void Test_Nothing_changes_while_the_game_runs()
        {
            Plugin("Peripeteia/BepInEx/plugins/A/A.dll", "a", "1.0");
            Plugin("new/BepInEx/plugins/A/A.dll", "a", "1.1");
            Zip("new");
            MakeSkin("skins/Red", "Red");
            // this program is the game, changed to one without a console window
            var program = File.ReadAllBytes(System.Reflection.Assembly.GetExecutingAssembly().Location);
            program[BitConverter.ToInt32(program, 0x3C) + 0x5C] = 2;
            File.WriteAllBytes(InGame("Peripeteia.exe"), program);

            game.Start();
            for (int i = 0; i < 100 && !File.Exists(InGame("started.txt")); i++) System.Threading.Thread.Sleep(50);
            using (var running = System.Diagnostics.Process.GetProcessesByName("Peripeteia").Single(p => p.MainModule.FileName.Equals(InGame("Peripeteia.exe"), StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    System.Threading.Thread.Sleep(100);
                    Same(game.Folder, File.ReadAllText(InGame("started.txt")));      // the game looks for its files in the folder it is started in
                    Fails(() => game.Start(), "is running already");
                    Fails(() => Install(At("new.zip")), "is running");
                    Fails(() => Mod.In(game).Single().Switch(game, false), "is running");
                    Fails(() => Mod.In(game).Single().Remove(game), "is running");
                    Same("a 1.0 on", Installed());
                    Install(Zip("skins"));          // Marie's Wardrobe takes new skins at any time
                    Skin.In(InGame("BepInEx/plugins/MariesWardrobe/Skins")).Single().Remove();
                    new Game(At("another game folder")).MustBeClosed();
                }
                finally { running.Kill(); running.WaitForExit(); }
            }
            Install(At("new.zip"));
            Same("a 1.1 on", Installed());
        }

        static void Test_Folders_without_mods_are_left_alone()
        {
            Write("Peripeteia/BepInEx/plugins/Stuff/readme.txt", "x");
            Write("Peripeteia/BepInEx/plugins/Stuff/native.dll", "not a .NET file");
            Same("", Installed());
        }

        static void Test_A_damaged_dll_does_no_harm()
        {
            Plugin("Peripeteia/BepInEx/plugins/Good/Good.dll", "good", "1.0");
            var dll = File.ReadAllBytes(InGame("BepInEx/plugins/Good/Good.dll"));
            var random = new Random(1);
            for (int i = 0; i < 300; i++)
            {
                var bad = i < 20 ? dll.Take(dll.Length * i / 20).ToArray() : (byte[])dll.Clone();
                for (int k = 0; i >= 20 && k < 1 + i / 20; k++) bad[random.Next(bad.Length)] = (byte)random.Next(256);
                Directory.CreateDirectory(InGame($"BepInEx/plugins/Bad{i}"));
                File.WriteAllBytes(InGame($"BepInEx/plugins/Bad{i}/Bad.dll"), bad);
            }
            Is(Mod.In(game).Any(m => m.Relative == "Good"), "the good one is gone");
        }

        // ---------------------------------------------------------------- downloads

        static void Test_Download()
        {
            var data = Noise(3_000_000, 2);
            long last = 0, size = 0;
            Action<long, long> progress = (d, s) => { last = d; size = s; };

            Web.Download(Serve(Answer("200 OK", data)), At("ok.bin"), progress, default).Wait();
            Is(File.ReadAllBytes(At("ok.bin")).SequenceEqual(data), "the file is different");
            Same("3000000 of 3000000", $"{last} of {size}");

            Is(Broken(() => Web.Download(Serve(Answer("200 OK", data, 1000)), At("cut.bin"), progress, default).Wait()), "half a file should be a mistake");
            Is(Broken(() => Web.Download(Serve(Answer("404 Not Found")), At("404.bin"), progress, default).Wait()), "404 should be a mistake");

            var stop = new System.Threading.CancellationTokenSource(500);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Is(Broken(() => Web.Download(Serve(Answer("200 OK", data, 1000, 10000)), At("silent.bin"), progress, stop.Token).Wait()), "should have stopped");
            Is(clock.ElapsedMilliseconds < 4000, $"Cancel took {clock.ElapsedMilliseconds} ms");
        }

        static bool Broken(Action action)
        {
            try { action(); return false; } catch (AggregateException) { return true; }
        }

        static byte[] Noise(int size, int seed) => new byte[size].Also(new Random(seed).NextBytes);

        static readonly List<string> asked = new List<string>();

        /// <summary>A web server that gives these answers, one after the other, and then is gone. It writes down what it was asked.</summary>
        static string Serve(params Action<Stream>[] answers)
        {
            asked.Clear();
            var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            server.Start();
            System.Threading.Tasks.Task.Run(() =>
            {
                foreach (var answer in answers)
                    using (var client = server.AcceptTcpClient())
                    using (var stream = client.GetStream())
                    {
                        var question = new byte[8192];
                        asked.Add(System.Text.Encoding.ASCII.GetString(question, 0, stream.Read(question, 0, question.Length)));
                        answer(stream);
                    }
                server.Stop();
            });
            return $"http://127.0.0.1:{((System.Net.IPEndPoint)server.LocalEndpoint).Port}/";
        }

        /// <param name="missing">How much more data it promises than it sends.</param>
        /// <param name="silence">How long it does nothing after sending the data.</param>
        static Action<Stream> Answer(string status, byte[] data = null, long missing = 0, int silence = 0) => stream =>
        {
            data = data ?? new byte[0];
            var head = System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nConnection: close\r\nContent-Length: {data.Length + missing}\r\n\r\n");
            stream.Write(head, 0, head.Length);
            stream.Write(data, 0, data.Length);
            System.Threading.Thread.Sleep(silence);
        };

        static void Test_ModDB_addresses()
        {
            Is(ModDB.Owns("https://www.moddb.com/x") && ModDB.Owns("https://fmt3.dl.dbolical.com/dl/x.zip?st=1") && ModDB.Owns("HTTPS://MODDB.COM"), "belongs to ModDB");
            foreach (var other in new[] { "https://moddb.com.evil.example/", "https://evilmoddb.com/", "https://evil.example/moddb.com", "file:///C:/moddb.com", "about:blank", "", null })
                Is(!ModDB.Owns(other) && !ModDB.IsPage(other) && !ModDB.IsWaitingPage(other), $"does not belong to ModDB: {other}");
            Is(ModDB.IsWaitingPage("https://www.moddb.com/addons/start/322756?referer=x"), "waiting page");
            Is(!ModDB.IsWaitingPage(ModDB.Addons + "/x?a=/start/") && !ModDB.IsPage("http://www.moddb.com/"), "no waiting page, no safe page");
        }

        static void Test_New_downloads()
        {
            Write("downloads/old.zip", "x");
            var arrivals = new Arrivals(At("downloads"));
            string Look() => string.Join(" ", arrivals.Look().Select(Path.GetFileName));
            Same("", Look());
            Write("downloads/new.zip", "half");
            Write("downloads/reserved.zip", "");            // Firefox does that
            Write("downloads/new2.zip.part", "x");
            Write("downloads/picture.png", "x");
            Write("downloads/folder.zip/x", "x");
            Same("", Look());                               // it could still be growing
            Write("downloads/new.zip", "the whole file");
            Same("", Look());
            Same("new.zip", Look());
            Same("", Look());                               // only once
            File.Move(At("downloads/new2.zip.part"), At("downloads/new2.zip"));
            Same("", Look());
            Same("new2.zip", Look());
            Write("downloads/old.zip", "another version");
            Same("", Look());
            Same("old.zip", Look());
            using (var writer = File.Open(At("downloads/a.7z"), FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                writer.WriteByte(1);
                writer.Flush();
                Same("", Look() + Look() + Look());         // somebody is still writing it
            }
            Same("a.7z", Look() + Look());                  // Windows may only tell the final size now
            FileSwap.DeleteFolder(At("downloads"));
            Same("", Look());
            Write("downloads/b.RAR", "x");
            Same("", Look());
            Same("b.RAR", Look());
            bool threw = false;
            try { new Arrivals(At("nowhere")); } catch (System.ComponentModel.Win32Exception) { threw = true; }
            Is(threw, "that folder doesn't exist");
            Is(Arrivals.InUsualFolder() != null, "the downloads folder of this PC");
        }

        static void Test_Looking_into_a_download()
        {
            Plugin("a/A.dll", "a", "1");
            Plugin("b/My mod/BepInEx/plugins/B/B.dll", "b", "1");
            Write("c/bepinex/plugins/Guns/ak.txt", "ak");
            MakeSkin("d/Red", "Red");
            Loader("e/");
            foreach (var mod in "abcde") Is(Package.MayHaveMod(Zip(mod.ToString())), $"there is something for the game in {mod}");
            Is(Package.MayHaveMod(Zip("b2".Also(_ => Plugin("b2/BepInEx/plugins/B/B.dll", "b", "1")), n => n.Replace('/', '\\'))), "made by an old Windows tool");
            Write("f/program.dll", "something else");
            Write("f/readme.txt", "How to install BepInPlugin");
            Is(!Package.MayHaveMod(Zip("f")), "another program");
            Write("g.zip", "not a zip");
            Is(!Package.MayHaveMod(At("g.zip")) && !Package.MayHaveMod(At("nowhere.zip")), "nothing to look into");

            Plugin("all/BepInEx/plugins/A/A.dll", "a", "1.0", "Slide");
            Write("all/BepInEx/plugins/Guns/ak.txt", "ak");
            MakeSkin("all/BepInEx/plugins/MariesWardrobe/Skins/Red", "Red");
            using (var package = Package.Open(Zip("all"))) Same("Slide 1.0, the skin Red, files for Guns", package.Contents);
            using (var package = Package.Open(At("e.zip"))) Same("BepInEx", package.Contents);
            for (int i = 0; i < 4; i++) MakeSkin("skins/" + i, "Skin " + i);
            using (var package = Package.Open(Zip("skins"))) Same("4 skins", package.Contents);
        }

        // ---------------------------------------------------------------- Linux

        /// <summary>Pretends that this is Wine. The folder "linux" is what Linux calls /</summary>
        static void OnLinux(Action test)
        {
            Linux.Here = true;
            Linux.Root = At("linux");
            Linux.Home = At("linux/home/marie");
            Linux.OwnDrive = "none";
            try { test(); }
            finally
            {
                Linux.Here = false;
                Linux.Root = "Z:";
                Linux.Home = null;
                Linux.OwnDrive = "C:";
            }
        }

        const string Manifest = "\"AppState\"\n{\n\t\"appid\"\t\t\"1437760\"\n\t\"installdir\"\t\t\"Peripeteia\"\n}\n";

        static void Test_Linux_paths()
        {
            Same(@"Z:\home\marie", Linux.HomeFrom(@"\??\Z:\home\marie"));
            foreach (var other in new[] { null, "", @"\??\unix\home\marie", "/home/marie" }) Is(Linux.HomeFrom(other) == null, $"no folder: {other}");
            Same(@"Z:\mnt\My games", Linux.InWine("/mnt/My games"));
            Same(@"D:\Games", Linux.InWine(@"D:\Games"));
            Same(@"Z:\Games", Linux.Outside(@"Z:\Games"));       // on Windows it's a drive like any other
            Same("Recycle Bin", Texts.T("Recycle Bin"));
            OnLinux(() =>
            {
                Same("/home/marie", Linux.Outside(Linux.Home));
                Same(@"C:\windows", Linux.Outside(@"C:\windows"));
                Same("trash", Texts.T("Recycle Bin"));
            });
        }

        static void Test_Linux_finds_the_game()
        {
            string Library(string path) => $"\t\"0\"\n\t{{\n\t\t\"path\"\t\t\"{path}\"\n\t\t\"label\"\t\t\"\"\n\t}}\n";
            Write("linux/home/marie/.local/share/Steam/steamapps/libraryfolders.vdf",
                "\"libraryfolders\"\n{\n" + Library("/home/marie/.local/share/Steam") + Library("/mnt/a|b") + Library("/mnt/My games") + "}\n");
            Write("linux/mnt/My games/steamapps/appmanifest_1437760.acf", Manifest);
            Write("linux/mnt/My games/steamapps/common/Peripeteia/Peripeteia.exe", "game");
            OnLinux(() =>
            {
                Same("/mnt/My games/steamapps/common/Peripeteia", Linux.Outside(Game.Find(null).Folder));
                Is(Game.Find(null).IsInLinuxSteam, "it belongs to the Linux Steam");
                FileSwap.DeleteFolder(At("linux/mnt"));
                Write("linux/home/marie/.var/app/com.valvesoftware.Steam/.local/share/Steam/steamapps/common/Peripeteia/Peripeteia.exe", "game");
                Same("/home/marie/.var/app/com.valvesoftware.Steam/.local/share/Steam/steamapps/common/Peripeteia", Linux.Outside(Game.Find(null).Folder));
                Same(game.Folder, Game.Find(game.Folder).Folder);       // the player's own choice comes first
            });
        }

        static void Test_Linux_starts_the_game()
        {
            Write("linux/games/steamapps/appmanifest_1437760.acf", Manifest);
            Write("linux/games/steamapps/common/Peripeteia/Peripeteia.exe", "game");
            File.Copy(System.Reflection.Assembly.GetExecutingAssembly().Location, At("winebrowser.exe"));
            string opener = Linux.Opener;
            var let = Linux.LetBepInExStart;
            Linux.Opener = At("winebrowser.exe");
            Linux.LetBepInExStart = () => throw new UserError("BepInEx may start");
            try
            {
                var steam = new Game(At("linux/games/steamapps/common/Peripeteia"));
                Is(!steam.IsInLinuxSteam, "this is Windows");
                OnLinux(() =>
                {
                    // An open Steam reads the address from its pipe. Here that is a normal file.
                    foreach (var home in new[] { "", "snap/steam/common/", ".var/app/com.valvesoftware.Steam/" })
                    {
                        var pipe = $"linux/home/marie/{home}.steam/steam.pipe";
                        Write(pipe, "");
                        steam.Start();
                        Same("'~/.steam/root/ubuntu12_32/steam' 'steam://rungameid/1437760'\n", File.ReadAllText(At(pipe)));
                        File.Delete(At(pipe));
                    }

                    // without one, Linux may be able to open Steam
                    Fails(() => steam.Start(), "found no open Steam");
                    for (int i = 0; i < 100 && !(File.Exists(At("opened.txt")) && File.ReadAllText(At("opened.txt")) != ""); i++) System.Threading.Thread.Sleep(50);
                    Same("steam://rungameid/1437760", File.ReadAllText(At("opened.txt")));
                    Loader("bep/");
                    using (var package = Package.Open(Zip("bep"))) Is(package.Install(steam).Contains("one more step"), "should point to the launch option");
                    Is(steam.CheckLoader() == PeripeteiaModManager.Loader.NeverStarted, "never started");

                    // any other copy runs in the manager's own Wine, and so does a Windows Steam in there
                    Fails(() => game.Start(), "BepInEx may start");
                    Is(Install(At("bep.zip")).Contains("Start the game once"), "needs nothing else");
                    Linux.OwnDrive = At("").Substring(0, 2);
                    Is(!steam.IsInLinuxSteam, "a Windows Steam");
                    Fails(() => steam.Start(), "BepInEx may start");
                });
            }
            finally
            {
                Linux.Opener = opener;
                Linux.LetBepInExStart = let;
            }
        }

        static void Test_Linux_downloads_folder()
        {
            string Downloads() => Linux.Downloads() is string folder ? Linux.Outside(folder) : "none";
            void Make(string folder) => Directory.CreateDirectory(At("linux/home/marie/" + folder));
            const string names = "linux/home/marie/.config/user-dirs.dirs";
            OnLinux(() =>
            {
                Same("none", Downloads());
                Is(Arrivals.InUsualFolder() == null, "nowhere to look");
                Make("Downloads");
                Same("/home/marie/Downloads", Downloads());
                Write(names, "# XDG_DOWNLOAD_DIR=\"$HOME/Old\"\nXDG_DESKTOP_DIR=\"$HOME/Desktop\"\nXDG_DOWNLOAD_DIR=\"$HOME/Für \\$ Marie\"\n");
                Make("Old");
                Same("/home/marie/Downloads", Downloads());         // the folder in the list doesn't exist
                Make("Für $ Marie");
                Same("/home/marie/Für $ Marie", Downloads());
                Same("/home/marie/Für $ Marie", Linux.Outside(Arrivals.InUsualFolder().Folder));
                Make("../../mnt/data/dl");
                Write(names, "XDG_DOWNLOAD_DIR=\"/mnt/data/dl/\"\n");
                Same("/mnt/data/dl", Downloads());
                Write(names, "XDG_DOWNLOAD_DIR=\"/mnt/a|b\"\n");
                Same("/home/marie/Downloads", Downloads());
            });
        }

        // ---------------------------------------------------------------- pictures

        static void Test_Pictures()
        {
            Is(Pictures.IsAddress("https://media.moddb.com/cache/images/downloads/1/323/322756/crop_120x90/a.gif"), "ModDB's own picture");
            foreach (var bad in new[] { "http://media.moddb.com/a.gif", "https://media.moddb.com.evil.example/a.gif", "https://evil.example/https://media.moddb.com/a.gif", "a.gif", "", null })
                Is(!Pictures.IsAddress(bad), $"not a picture on ModDB: {bad}");

            byte[] first = Noise(200_000, 3), second = Noise(150_000, 4);
            void Age(string file) => File.SetLastWriteTime(file, DateTime.Now.AddDays(-8));
            var address = Serve(Answer("200 OK", first), Answer("304 Not Modified"), Answer("200 OK", second), Answer("200 OK", first, second.Length)) + "x/a.gif";

            var picture = Pictures.Get(address).Result;
            Is(File.ReadAllBytes(picture).SequenceEqual(first), "the picture is different");
            Same(picture, Pictures.Get(address).Result);
            Same("1 questions", asked.Count + " questions");                // the second time it came from the folder

            Age(picture);                                                 // a week later: ModDB says it's the same
            Same(picture, Pictures.Get(address).Result);
            Is(asked.Count == 2 && asked[1].Contains("If-Modified-Since: ") && File.ReadAllBytes(picture).SequenceEqual(first), "should have asked whether it changed");
            Same(picture, Pictures.Get(address).Result);
            Same("2 questions", asked.Count + " questions");                // good for another week

            Age(picture);                                                 // and now there is another one
            Is(File.ReadAllBytes(Pictures.Get(address).Result).SequenceEqual(second), "should be the new picture");
            Age(picture);                                                 // the connection breaks
            Is(File.ReadAllBytes(Pictures.Get(address).Result).SequenceEqual(second), "should have kept the old one");
            Age(picture);                                                 // no internet at all
            Is(File.ReadAllBytes(Pictures.Get(address).Result).SequenceEqual(second), "should have kept the old one");
            Is(Broken(() => Pictures.Get(address + "2").Wait()), "a new picture without internet");
        }

        static void Test_The_feed()
        {
            string Item(string name, string page, string picture) => $"<item><title>{name}</title><link>https://www.moddb.com/games/peripeteia/addons/{page}</link>"
                + (picture == null ? "" : $"<enclosure url=\"{picture}\" length=\"0\" type=\"image/gif\" />") + "</item>";
            const string images = "https://media.moddb.com/cache/images/downloads/1/";
            var text = "<?xml version=\"1.0\" encoding=\"utf-8\"?><rss version=\"2.0\"><channel><title>Addon files RSS feed &#45; Peripeteia - ModDB</title>"
                + Item("Marie&#039;s Wardrobe", "maries-wardrobe", images + "2/thumb_620x2000/mw.png") + Item("GUN PACK", "gun-pack", images + "3/other_size/g.gif")
                + Item("Elsewhere", "elsewhere", "https://evil.example/x.gif") + Item("Without", "without", null) + "</channel></rss>";
            var feed = Feed.Parse(text);
            Same(images + "2/crop_120x90/mw.png", feed.Picture("https://www.moddb.com/games/peripeteia/addons/maries-wardrobe", "another name"));
            Same(images + "3/other_size/g.gif", feed.Picture(null, "Gun Pack"));                // not in the mod list, but the same name
            Is(feed.Picture("https://www.moddb.com/games/peripeteia/addons/x", "GUN PACK") == null, "the page counts, not the name");
            Is(feed.Picture(null, "Elsewhere") == null && feed.Picture(null, "Without") == null && feed.Picture(null, null) == null, "no picture");

            Feed.Address = Serve(Answer("200 OK", System.Text.Encoding.UTF8.GetBytes(text)), Answer("200 OK", System.Text.Encoding.UTF8.GetBytes("<!DOCTYPE html><title>Just a moment...")));
            Is(Feed.Local().Picture(null, "GUN PACK") == null, "nothing saved yet");
            Is(Feed.Download().Result.Picture(null, "GUN PACK") != null && Feed.Local().Picture(null, "GUN PACK") != null, "downloaded and saved");
            Is(Feed.Download().Result == null && asked.Count == 1, "asked again too early");
            File.SetLastWriteTime(Path.Combine(Store.Folder, "addons.xml"), DateTime.Now.AddHours(-4));
            Is(Feed.Download().Result == null && asked.Count == 2 && Feed.Local().Picture(null, "GUN PACK") != null, "a web page instead of the feed");
        }

        // ---------------------------------------------------------------- versions and the list

        static void Test_Versions()
        {
            var order = new[] { "", "0.9", "0.10", "1.0.0-test", "1.0", "1.0.1", "v1.2", "1.10.0", "2.0+abc" };
            for (int i = 0; i < order.Length; i++)
                for (int j = 0; j < order.Length; j++)
                    Is(Math.Sign(Versions.Compare(order[i], order[j])) == Math.Sign(i.CompareTo(j)), $"\"{order[i]}\" against \"{order[j]}\"");
            Is(Versions.Compare("1.2", "1.2.0") == 0 && Versions.Compare("1.0.0+a", "v1.0") == 0 && Versions.Compare(null, "") == 0, "same versions");
        }

        static void Test_Mod_list()
        {
            const string page = "https://www.moddb.com/games/peripeteia/addons/x";
            var list = ModList.Parse("{\"updated\":\"2026-12-23\",\"something new\":[1],\"mods\":["
                + "{\"name\":\"A\",\"guid\":\"a.b\",\"version\":\"1.0\",\"page\":\"" + page + "\"},"
                + "{\"name\":\"no guid\",\"version\":\"1.0\",\"page\":\"" + page + "\"},"
                + "{\"name\":\"B\",\"guid\":\"b\",\"version\":\"1.0\",\"page\":\"" + page + "\",\"picture\":\"https://evil.example/x.png\"},"
                + "{\"name\":\"C\",\"guid\":\"c\",\"version\":\"1.0\",\"page\":\"" + page + "\",\"picture\":\"https://media.moddb.com/x.png\"},"
                + "{\"name\":\"elsewhere\",\"guid\":\"c\",\"version\":\"1.0\",\"page\":\"https://moddb.com.evil.example/x\"}]}");
            Same("A,B,C", string.Join(",", list.Mods.Select(m => m.Name)));
            Is(list.Mods[1].Picture == null && list.Mods[2].Picture != null, "only pictures from ModDB");
            Plugin("Peripeteia/BepInEx/plugins/A/A.dll", "A.B", "1.0");
            Same("A", list.Find(Mod.In(game).Single()).Name);
            foreach (var broken in new[] { "", "{", "[]", "{\"mods\":3}", "{\"updated\":\"x\"}", "404: Not Found" })
            {
                bool threw = false;
                try { ModList.Parse(broken); } catch (Exception e) when (!(e is NullReferenceException)) { threw = true; }
                Is(threw, $"should not be taken as a list: {broken}");
            }
        }

        static void Test_A_newer_list_without_pictures()
        {
            string List(string version, string picture) => "{\"updated\":\"2026-12-23\",\"mods\":[{\"name\":\"A\",\"guid\":\"a\",\"version\":\"" + version + "\",\"page\":\"https://www.moddb.com/games/peripeteia/addons/x\""
                + (picture == null ? "" : ",\"picture\":\"https://media.moddb.com/" + picture + "\"") + "},"
                + "{\"name\":\"New\",\"guid\":\"new" + version + "\",\"version\":\"1.0\",\"page\":\"https://www.moddb.com/games/peripeteia/addons/y\"}]}";
            string Shown() => string.Join(", ", ModList.Local().Mods.Select(m => m.Version + " " + (m.Picture ?? "none").Split('/').Last()));
            string bundled = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "modlist.json"), saved = Path.Combine(Store.Folder, "modlist.json");
            Directory.CreateDirectory(Store.Folder);
            Same("", Shown());                                  // no list at all
            File.WriteAllText(saved, List("1.1", null));
            Same("1.1 none, 1.0 none", Shown());                // nothing came with the manager
            try
            {
                File.WriteAllText(bundled, List("1.0", "came-with-it.png"));
                Same("1.1 came-with-it.png, 1.0 none", Shown());
                File.WriteAllText(saved, List("1.1", "newer.png"));
                Same("1.1 newer.png, 1.0 none", Shown());
            }
            finally { File.Delete(bundled); }
        }

        static void Test_The_real_mod_list()
        {
            var text = File.ReadAllText(Path.Combine(Source(), "modlist.json"));
            var list = ModList.Parse(text);
            Same(text.Split(new[] { "\"guid\"" }, StringSplitOptions.None).Length - 1 + " mods", list.Mods.Count + " mods");
            Is(list.Mods.Select(m => m.Guid.ToLowerInvariant()).Distinct().Count() == list.Mods.Count, "a guid is in the list twice");
            Is(list.Mods.Select(m => m.Page).Distinct().Count() == list.Mods.Count, "a page is in the list twice");
            foreach (var mod in list.Mods)
                Is(!string.IsNullOrEmpty(mod.About) && !string.IsNullOrEmpty(mod.Author) && !string.IsNullOrEmpty(mod.WorksWith), $"{mod.Name} lacks something");
            Same("", string.Join(", ", list.Mods.Where(m => m.Picture == null).Select(m => m.Name + " has no picture")));
        }

        /// <summary>The folder with the manager's source code.</summary>
        static string Source()
        {
            var folder = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (folder != null && !File.Exists(Path.Combine(folder.FullName, "modlist.json"))) folder = folder.Parent;
            Is(folder != null, "modlist.json not found");
            return folder.FullName;
        }

        static void Test_Texts_are_translated()
        {
            // everything the manager can say: T("...") and new UserError("...") in the code, {my:T '...'} in the windows, and the bundled mod list
            var said = new HashSet<string>(ModList.Parse(File.ReadAllText(Path.Combine(Source(), "modlist.json"))).Mods.Select(m => m.About));
            foreach (var file in new[] { Source(), Path.Combine(Source(), "Core") }.SelectMany(f => Directory.GetFiles(f)))
            {
                var code = file.EndsWith(".cs") ? @"(?:\bT\(|UserError\((?:e, )?)""((?:[^""\\]|\\.)*)""" : file.EndsWith(".xaml") ? @"\{my:T '([^']*)'\}" : null;
                if (code != null) said.UnionWith(Regex.Matches(File.ReadAllText(file), code).Cast<Match>().Select(m => m.Groups[1].Value.Replace("\\n", "\n").Replace("\\\"", "\"")));
            }
            Is(said.Count > 150, $"found only {said.Count} texts");

            string Gaps(string text) => string.Join(" ", Regex.Matches(text, @"\{\d\}").Cast<Match>().Select(m => m.Value).OrderBy(g => g));
            foreach (var language in Texts.Languages.Skip(1))
            {
                var has = language.Translations;
                Same("", string.Join("\n", said.Where(s => !has.ContainsKey(s) || has[s] == "").Select(s => $"{language.Name} lacks: {s}")));
                Same("", string.Join("\n", has.Keys.Where(s => !said.Contains(s)).Select(s => $"{language.Name}, never used: {s}")));
                foreach (var pair in has) Same(Gaps(pair.Key), Gaps(pair.Value));
                // a sentence that names a button has to call it what it says on it
                Is(has.Values.Count(v => v.Contains(has["Start game"])) >= 2 && has.Values.Count(v => v.Contains(has["Install a file..."])) >= 2, $"{language.Name}: a button has another name in a text");
                Is(File.Exists(Path.Combine(Source(), "Languages", language.Name + ".png")), $"{language.Name} has no flag");
            }
            Same("0", Texts.Languages[0].Translations.Count.ToString());
        }

        static void Test_Texts_in_another_language()
        {
            Same("English", Texts.Find(null).Name);
            Same("English", Texts.Find("Klingon").Name);
            Plugin("new/BepInEx/plugins/Slide/Slide.dll", "a", "1.1", "Slide {0}");     // a name with a gap in it must not be filled in
            Zip("new");
            Texts.Now = Texts.Find("German");
            try
            {
                Same("Slide {0} 1.1 ist installiert.", Install(At("new.zip")));
                Same("no such text", Texts.T("no such text"));
                var error = new UserError("{0} is a link to another place. Remove it by hand.", "x");
                Same("x is a link to another place. Remove it by hand.", error.Message);
                Same("x ist eine Verknüpfung zu einem anderen Ort. Entferne sie von Hand.", error.Shown);
                Is(File.ReadAllText(Store.LogFile).Contains("Installed: Slide {0} 1.1"), "the log should be in English");
            }
            finally { Texts.Now = Texts.Languages[0]; }
            OnLinux(() => Same("x is in the trash.", Texts.T("{0} is in the Recycle Bin.", "x")));

            Store.Save(new Settings { Language = "Polish", GameFolder = "x" });
            Same("Polish", Store.LoadSettings().Language);
            File.WriteAllText(Path.Combine(Store.Folder, "settings.json"), "{\"gameFolder\":\"x\"}");      // from an older version
            Same("English", Texts.Find(Store.LoadSettings().Language).Name);
            File.Delete(Path.Combine(Store.Folder, "settings.json"));
        }

        static T Also<T>(this T value, Action<T> action) { action(value); return value; }
    }
}
