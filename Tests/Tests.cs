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
        /// <param name="kind">The class that it is made from. It tells for which games the mod is.</param>
        /// <param name="only">The programs in its [BepInProcess] lines.</param>
        /// <param name="uses">Classes of the game.</param>
        static void Plugin(string relative, string guid, string version, string name = null, string kind = "BepInEx.Unity.IL2CPP.BasePlugin", string only = "", string uses = "") => Dll(relative, module =>
        {
            AssemblyNameReference Library(string its)
            {
                var library = module.AssemblyReferences.FirstOrDefault(r => r.Name == its);
                if (library == null) module.AssemblyReferences.Add(library = new AssemblyNameReference(its, new Version(6, 0)));
                return library;
            }
            TypeReference Class(string full, string library) => new TypeReference(full.Contains(".") ? full.Substring(0, full.LastIndexOf('.')) : "", full.Substring(full.LastIndexOf('.') + 1), module, Library(library));
            CustomAttribute Line(string attribute, params string[] texts)
            {
                var constructor = new MethodReference(".ctor", module.TypeSystem.Void, Class(attribute, "BepInEx.Core")) { HasThis = true };
                var line = new CustomAttribute(constructor);
                foreach (var text in texts)
                {
                    constructor.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
                    line.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, text));
                }
                return line;
            }
            string[] Words(string text) => text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

            var type = new TypeDefinition("Mod", "Plugin", TypeAttributes.Public | TypeAttributes.Class, Class(kind, kind.Substring(0, kind.LastIndexOf('.'))));
            type.CustomAttributes.Add(Line("BepInEx.BepInPlugin", guid, name ?? guid, version));
            foreach (var program in Words(only)) type.CustomAttributes.Add(Line("BepInEx.BepInProcess", program));
            foreach (var used in Words(uses))
            {
                var parts = used.Split('/');        // Door/State is a class inside the class Door
                var its = Class(parts[0], "Assembly-CSharp");
                if (parts.Length > 1) its = new TypeReference("", parts[1], module, its.Scope) { DeclaringType = its };
                type.Fields.Add(new FieldDefinition("a" + type.Fields.Count, FieldAttributes.Private, its));
            }
            module.Types.Add(type);
        });

        /// <summary>The list of the game's classes that BepInEx makes.</summary>
        static void Classes(params string[] names) => Dll("Peripeteia/BepInEx/interop/Assembly-CSharp.dll", module =>
        {
            foreach (var name in names)
                module.Types.Add(new TypeDefinition(name.Contains(".") ? name.Substring(0, name.LastIndexOf('.')) : "", name.Substring(name.LastIndexOf('.') + 1), TypeAttributes.Public | TypeAttributes.Class, module.TypeSystem.Object));
        });

        static void Dll(string relative, Action<ModuleDefinition> fill)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At(relative)));
            using (var assembly = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition(Path.GetFileNameWithoutExtension(relative), new Version(1, 0)), "main", ModuleKind.Dll))
            {
                fill(assembly.MainModule);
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

        /// <summary>The way the window installs a file.</summary>
        static string Install(string file)
        {
            using (var package = Package.Open(file))
            {
                var stays = package.KeepNewer(Mod.In(game));
                return string.Join(" ", stays.Prepend(package.Install(game)));
            }
        }

        /// <summary>What the window asks before it installs a file.</summary>
        static string Asked(string file)
        {
            using (var package = Package.Open(file))
            {
                var present = Mod.In(game);
                package.KeepNewer(present);
                return string.Join(" ", package.Doubts(present, game.Classes()));
            }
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

        // ---------------------------------------------------------------- mods for Peripeteia, and others

        static void Test_Mods_for_Peripeteia()
        {
            int count = 0;
            bool Fits(string kind = "BepInEx.Unity.IL2CPP.BasePlugin", string only = "", string uses = "")
            {
                var file = $"mods/{++count}.dll";
                Plugin(file, "a", "1", null, kind, only, uses);
                return PeripeteiaModManager.Plugin.Read(At(file)).Single().Fits(game.Classes());
            }
            Is(Fits(), "an ordinary mod");
            foreach (var kind in new[] { "BepInEx.BaseUnityPlugin", "BepInEx.Unity.Mono.BaseUnityPlugin", "BepInEx.IL2CPP.BasePlugin", "BepInEx.NET.Common.BasePlugin" })
                Is(!Fits(kind), $"BepInEx doesn't load this in Peripeteia: {kind}");
            Is(Fits("Some.Library.ModBase"), "nothing speaks against it");
            Is(!Fits(only: "OtherGame.exe") && !Fits(only: "OtherGame.exe Peripeteia2.exe"), "only for other games");
            Is(Fits(only: "Peripeteia.exe") && Fits(only: "peripeteia") && Fits(only: "OtherGame.exe Peripeteia.exe"), "for this one");

            Is(game.Classes() == null && Fits(uses: "PlayerControl"), "nobody knows the game's classes before the first start");
            Write("Peripeteia/BepInEx/interop/Assembly-CSharp.dll", "x");
            Is(game.Classes() == null && Fits(uses: "PlayerControl"), "a damaged file");
            Classes("Shoot", "Door", "Some.Space.Lamp");
            Same("<Module> Door Shoot Some.Space.Lamp", string.Join(" ", game.Classes().OrderBy(c => c, StringComparer.Ordinal)));
            Is(Fits() && Fits(uses: "Shoot Door Some.Space.Lamp"), "everything is there");
            Is(Fits(uses: "Shoot Door Gone Gone2"), "from before a big game update");
            Is(Fits(uses: "Shoot Shoot/Mode Shoot/State Shoot/Kind"), "classes inside a class");
            Is(!Fits(uses: "Door PlayerControl ShipStatus") && !Fits(uses: "PlayerControl") && !Fits(uses: "Other.Space.Lamp"), "for another game, even when that one has doors too");
            Is(!Fits("BepInEx.BaseUnityPlugin", uses: "Shoot Door"), "the classes don't help when BepInEx can't load it");
        }

        static void Test_Questions()
        {
            Classes("Shoot", "Door");
            Plugin("Peripeteia/BepInEx/plugins/Slide/Slide.dll", "slide", "1.0", "Slide");
            Plugin("Peripeteia/BepInEx/plugins-off/Somebody/Guns/Guns.dll", "guns", "1.0", "Guns");
            // no questions: nobody has to know a mod, it only has to be one for Peripeteia
            Plugin("a/BepInEx/plugins/Unknown/Unknown.dll", "somebody.unknown", "0.3", "Unknown", uses: "Shoot");
            Plugin("a/BepInEx/plugins/Unknown/Helper.dll", "somebody.helper", "1.0", "Helper");
            Write("a/BepInEx/plugins/Unknown/library.dll", "x");
            Same("", Asked(Zip("a")));
            Plugin("b/Slide.dll", "slide", "1.0", "Slide");
            Same("", Asked(Zip("b")));
            Plugin("c/BepInEx/plugins/Slide/Slide.dll", "slide", "0.9", "Slide");
            Plugin("c/BepInEx/plugins/New/New.dll", "new", "1.0", "New");
            Same("", Asked(Zip("c")));                                          // the newer Slide stays, the window says so
            Write("d/BepInEx/plugins/slide/Languages/Greek.txt", "x");
            Write("d/BepInEx/plugins/Somebody/Guns/ak.txt", "x");
            Same("", Asked(Zip("d")));                                          // both are there
            MakeSkin("e/Red", "Red");
            Same("", Asked(Zip("e")));
            Plugin("e2/BepInEx/plugins/New/New.dll", "new", "1.0", "New");
            Write("e2/BepInEx/plugins/Missing/x.txt", "x");
            Same("", Asked(Zip("e2")));                                         // files that go along with a mod
            Loader("f/");
            Same("", Asked(Zip("f")));

            Plugin("g/BepInEx/plugins/Other/Other.dll", "other", "1.0", "Other", "BepInEx.BaseUnityPlugin");
            Plugin("g/BepInEx/plugins/Good/Good.dll", "good", "1.0", "Good");
            Same("Other doesn't seem to be made for Peripeteia, so it probably won't work.", Asked(Zip("g")));
            Plugin("h/Among.dll", "among", "1.0", "Among", uses: "PlayerControl");
            Same("Among doesn't seem to be made for Peripeteia, so it probably won't work.", Asked(Zip("h")));
            Plugin("i/BepInEx/plugins/Slide/Slide.dll", "slide", "0.9", "Slide");
            Same("Slide 0.9 is older than the 1.0 you have.", Asked(Zip("i")));
            Write("j/BepInEx/plugins/Slide/x.txt", "x");
            Write("j/BepInEx/plugins/Missing/x.txt", "x");
            Same("There is no mod in this file, only files for Missing.", Asked(Zip("j")));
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

        // ---------------------------------------------------------------- several mods in one file, and older versions

        static void Test_Pack_keeps_newer_mods()
        {
            Plugin("Peripeteia/BepInEx/plugins/DodgeMod/DodgeMod.dll", "dodge", "1.2.0", "Dodge");
            Write("Peripeteia/BepInEx/plugins/DodgeMod/README.txt", "of 1.2.0");
            Plugin("Peripeteia/BepInEx/plugins/SlidingMod/SlidingMod.dll", "slide", "1.0", "Sliding");
            var mine = File.ReadAllBytes(InGame("BepInEx/plugins/DodgeMod/DodgeMod.dll"));
            Plugin("new/BepInEx/plugins/DodgeMod/DodgeMod.dll", "Dodge", "1.1.0", "Dodge");     // a GUID counts in capitals and in small letters
            Write("new/BepInEx/plugins/DodgeMod/README.txt", "of 1.1.0");
            Write("new/BepInEx/plugins/DodgeMod/old.txt", "x");
            Plugin("new/BepInEx/plugins/SlidingMod/SlidingMod.dll", "slide", "1.1", "Sliding");
            Plugin("new/BepInEx/plugins/Versus/Versus.dll", "versus", "1.2.5", "Versus");
            Write("new/README.txt", "of the pack");
            Same("Sliding 1.1 is installed (it was 1.0). Versus 1.2.5 is installed. Dodge 1.2.0 stays, because this file only has the older 1.1.0.", Install(Zip("new")));
            Same("dodge 1.2.0 on, slide 1.1 on, versus 1.2.5 on", Installed());
            Same("DodgeMod/DodgeMod.dll DodgeMod/README.txt SlidingMod/SlidingMod.dll Versus/Versus.dll", Files("BepInEx/plugins"));
            Is(mine.SequenceEqual(File.ReadAllBytes(InGame("BepInEx/plugins/DodgeMod/DodgeMod.dll"))), "the newer DLL was changed");
            Same("of 1.2.0", File.ReadAllText(InGame("BepInEx/plugins/DodgeMod/README.txt")));

            // once more, now the rest is there in the same version
            Same("Sliding 1.1 is installed. Versus 1.2.5 is installed. Dodge 1.2.0 stays, because this file only has the older 1.1.0.", Install(At("new.zip")));
            // only one mod is left over: the readme of the pack isn't its readme
            Plugin("Peripeteia/BepInEx/plugins/Versus/Versus.dll", "versus", "1.3", "Versus");
            Same("Sliding 1.1 is installed. Dodge 1.2.0 stays, because this file only has the older 1.1.0. Versus 1.3 stays, because this file only has the older 1.2.5.", Install(At("new.zip")));
            Same("SlidingMod.dll", Files("BepInEx/plugins/SlidingMod"));
        }

        static void Test_Pack_with_all_mods_in_one_folder()
        {
            Plugin("Peripeteia/BepInEx/plugins/DodgeMod/DodgeMod.dll", "dodge", "1.2.0", "Dodge");
            Write("Peripeteia/BepInEx/plugins/DodgeMod/README.txt", "of Dodge");
            Plugin("a/BepInEx/plugins/Versus/DodgeMod.dll", "dodge", "1.1.0", "Dodge");
            Plugin("a/BepInEx/plugins/Versus/SlidingMod.dll", "slide", "1.1", "Sliding");
            Plugin("a/BepInEx/plugins/Versus/Versus.dll", "versus", "1.2.5", "Versus");
            Write("a/BepInEx/plugins/Versus/arena.png", "x");
            using (var package = Package.Open(Zip("a"))) Same("Dodge 1.1.0, Sliding 1.1, Versus 1.2.5", package.Contents);
            Same("Versus 1.2.5 is installed. Dodge 1.2.0 stays, because this file only has the older 1.1.0.", Install(At("a.zip")));
            Same("DodgeMod/DodgeMod.dll DodgeMod/README.txt Versus/SlidingMod.dll Versus/Versus.dll Versus/arena.png", Files("BepInEx/plugins"));

            // no folders at all, so the first DLL gives the folder its name. That must not be the folder of the player's Dodge.
            FileSwap.DeleteFolder(InGame("BepInEx/plugins/Versus"));
            Plugin("b/DodgeMod.dll", "dodge", "1.1.0", "Dodge");
            Plugin("b/Versus.dll", "versus", "1.2.5", "Versus");
            Write("b/README.txt", "of the pack");
            Same("Versus 1.2.5 is installed. Dodge 1.2.0 stays, because this file only has the older 1.1.0.", Install(Zip("b")));
            Same("DodgeMod/DodgeMod.dll DodgeMod/README.txt Versus/README.txt Versus/Versus.dll", Files("BepInEx/plugins"));
            Same("of Dodge", File.ReadAllText(InGame("BepInEx/plugins/DodgeMod/README.txt")));

            // all of them loose in "plugins", from a folder with write-protected files
            FileSwap.DeleteFolder(InGame("BepInEx/plugins/Versus"));
            Plugin("c/BepInEx/plugins/DodgeMod.dll", "dodge", "1.1.0", "Dodge");
            Plugin("c/BepInEx/plugins/Versus.dll", "versus", "1.2.5", "Versus");
            foreach (var file in Directory.GetFiles(At("c"), "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.ReadOnly);
            Same("Versus 1.2.5 is installed. Dodge 1.2.0 stays, because this file only has the older 1.1.0.", Install(At("c")));
            Same("DodgeMod/DodgeMod.dll DodgeMod/README.txt Versus.dll", Files("BepInEx/plugins"));
            foreach (var file in Directory.GetFiles(At("c"), "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);

            // the same Dodge as the player's: Versus is new, it doesn't replace "1.1.0"
            Plugin("Peripeteia/BepInEx/plugins/DodgeMod/DodgeMod.dll", "dodge", "1.1.0", "Dodge");
            Same("Versus 1.2.5 is installed.", Install(Zip("d".Also(_ => { Plugin("d/BepInEx/plugins/V/DodgeMod.dll", "dodge", "1.1.0", "Dodge"); Plugin("d/BepInEx/plugins/V/Versus2.dll", "versus2", "1.2.5", "Versus"); }))));
        }

        static void Test_Older_versions_on_purpose()
        {
            // nothing but older mods in the file: the window asks, and then they are installed
            Plugin("Peripeteia/BepInEx/plugins/A/A.dll", "a", "2.0");
            Plugin("Peripeteia/BepInEx/plugins/B/B.dll", "b", "2.0");
            Plugin("one/BepInEx/plugins/A/A.dll", "a", "1.0");
            using (var package = Package.Open(Zip("one")))
            {
                Same("0", package.KeepNewer(Mod.In(game)).Count.ToString());
                Same("a 2.0", string.Join(", ", package.Mods.SelectMany(m => m.Plugins).Select(p => p.NewerIn(Mod.In(game))).Select(p => $"{p.Guid} {p.Version}")));     // what the question says
            }
            Same("a 1.0 is installed (it was 2.0).", Install(At("one.zip")));
            Plugin("Peripeteia/BepInEx/plugins/A/A.dll", "a", "2.0");
            Plugin("all/BepInEx/plugins/A/A.dll", "a", "1.0");
            Plugin("all/BepInEx/plugins/B/B.dll", "b", "1.0");
            Write("all/BepInEx/plugins/C/data.txt", "x");
            Same("a 1.0 is installed (it was 2.0). b 1.0 is installed (it was 2.0). New files for C are installed.", Install(Zip("all")));
        }

        static void Test_Pack_and_mods_that_are_off()
        {
            Plugin("Peripeteia/BepInEx/plugins-off/A/A.dll", "a", "2.0");           // newer, but switched off
            Plugin("Peripeteia/BepInEx/plugins/B/B.dll", "b", "1.0");               // the one the game loads is older than the one in the file
            Plugin("Peripeteia/BepInEx/plugins-off/in-use/B-3.dll", "b", "3.0");
            Plugin("Peripeteia/BepInEx/plugins/C/C.dll", "c", "1.0");               // two copies are on: the game loads the newer one
            Plugin("Peripeteia/BepInEx/plugins/C new/C.dll", "c", "3.0");
            foreach (var name in new[] { "a", "b", "c" }) Plugin($"new/BepInEx/plugins/{name.ToUpper()}/{name.ToUpper()}.dll", name, "1.5");
            Same("b 1.5 is installed (it was 1.0). a 2.0 stays, because this file only has the older 1.5. c 3.0 stays, because this file only has the older 1.5.", Install(Zip("new")));
            Same("a 2.0 off, b 1.5 on, b 3.0 off, c 1.0 on, c 3.0 on", Installed());
        }

        static void Test_Pack_with_an_older_wardrobe_and_skins()
        {
            Loader();
            Write("Peripeteia/BepInEx/interop/Assembly-CSharp.dll", "x");
            Write("Peripeteia/doorstop_config.ini", "the player's");
            Wardrobe();
            Loader("new/");
            Plugin("new/BepInEx/plugins/MariesWardrobe/MariesWardrobe.dll", Skin.Wardrobe, "1.0.6", "Marie's Wardrobe");
            MakeSkin("new/BepInEx/plugins/MariesWardrobe/Skins/Red", "Red");
            Same("The skin Red is installed. Press L in the game for the skin menu. Marie's Wardrobe 1.0.7 stays, because this file only has the older 1.0.6.", Install(Zip("new")));
            Same("MariesWardrobe.dll Skins/Red/model.glb Skins/Red/skin.txt", Files("BepInEx/plugins/MariesWardrobe"));
            Same(Skin.Wardrobe + " 1.0.7 on", Installed());
            Same("the player's", File.ReadAllText(InGame("doorstop_config.ini")));      // BepInEx was there, so it isn't installed again

            Loader("skins/");
            MakeSkin("skins/Blue", "Blue");
            Same("The skin Blue is installed. Press L in the game for the skin menu.", Install(Zip("skins")));
            Same("the player's", File.ReadAllText(InGame("doorstop_config.ini")));
            Loader("bep/");
            Is(Install(Zip("bep")).StartsWith("BepInEx is installed."), "a file with nothing but BepInEx installs it again");
            Same("ini", File.ReadAllText(InGame("doorstop_config.ini")));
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

        static void Test_Programs_in_skins()
        {
            Wardrobe();
            MakeSkin("a/Red", "Red");
            Plugin("a/Red/evil.dll", "evil", "1");
            using (var package = Package.Open(Zip("a"))) Same("evil 1, the skin Red", package.Contents);        // a mod is a mod, it doesn't hide in the skin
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

        static void Test_New_version_that_looks_the_same_from_outside()
        {
            var file = InGame("BepInEx/plugins/Slide/Slide.dll");
            var time = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
            string Version(string version)
            {
                Plugin("Peripeteia/BepInEx/plugins/Slide/Slide.dll", "a", version);
                File.SetLastWriteTimeUtc(file, time);
                return $"{Mod.In(game).Single().Main.Version} {new FileInfo(file).Length} {Mod.In(game).Single().Main.Md5 == Package.Md5(file)}";
            }
            var before = Version("1.0");
            Same(before.Replace("1.0", "1.1"), Version("1.1"));
            Is(before.EndsWith(" True"), before);

            // and one that another program doesn't let go of for a moment
            using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Is(Mod.In(game).Count == 0, "can't be read now");
            Same("1.1", Mod.In(game).Single().Main.Version);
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
            foreach (var all in new[] { ModDB.Addons, ModDB.Addons + "/", ModDB.Updates, ModDB.Addons + "?sort=name-asc" }) Is(ModDB.IsList(all), all);
            foreach (var other in new[] { ModDB.Addons + "?filter=t&sort=x", ModDB.Addons + "/page/2", ModDB.Addons + "/x", ModDB.Addons + "x", "https://www.moddb.com/games/other/addons", "https://evil.example/games/peripeteia/addons", null })
                Is(!ModDB.IsList(other), $"not the list: {other}");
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
            Write("downloads/Addons - Peripeteia - ModDB.html", "x");
            Write("downloads/Addons - Peripeteia - ModDB_files/x.html", "x");
            Write("downloads/a.MHTML", "x");
            Same("", Look());
            Same("a.MHTML|Addons - Peripeteia - ModDB.html", string.Join("|", arrivals.Look().Select(Path.GetFileName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)));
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
            // Wine crashes with fonts that have one sign for "ffi". One without it that every Wine has must come before them
            Is(Linux.Fonts.StartsWith("Liberation Sans, Arial, Tahoma, "), "fonts: " + Linux.Fonts);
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

        const string AddonPage = "https://www.moddb.com/games/peripeteia/addons/", AddonPicture = "https://media.moddb.com/cache/images/downloads/1/324/";

        /// <summary>An addon on the made-up ModDB of these tests.</summary>
        sealed class Made
        {
            public string Name, File, Md5, About = "It is good.", Author = "Somebody", Added = "2026-12-01T10:00:00+00:00", Changed = "2026-12-01T10:00:00+00:00";
            public string Page => Name.ToLowerInvariant().Replace(' ', '-').Replace("'", "");
        }

        static string Html(string text) => System.Net.WebUtility.HtmlEncode(text);
        static string Cut(string text) => Html(text.Length > 60 ? text.Substring(0, 60) + "..." : text);

        /// <summary>A line in ModDB's list, written the way ModDB does it.</summary>
        static string ListRow(string page, string name, string changed, string about, string picture = AddonPicture + "1/crop_120x90/x.png") => $@"
            <div class=""row rowcontent rowcategory125 rowlicence2 rowtimeframe1 clear"">
                {(picture == null ? "" : $@"<a href=""{page}"" title=""{Html(name)}"" class=""image""><img src=""{picture}"" alt=""{Html(name)}"" /></a>")}
                <div class=""content"">
                    <h4><a href=""{page}"">{Html(name)}</a></h4>
                    <span class=""date"">
                        <time datetime=""{changed}"">5hours ago</time>            </span>
                    <span class=""subheading"">
                        GUI              </span>
                    {(about == null ? "" : $"<p>{Cut(about)}</p>")}            <p class=""filtersearch"" style=""display: none;"">{Html(name.ToLowerInvariant())} gui</p>
                </div>
            </div>";

        const string GameBox = @"<div class=""normalbox menubox"" id=""gamesinfo""><span class=""heading"">Profile</span><h5>Creator</h5> <span class=""summary""><a href=""/company/x"">Somebody else</a></span></div>";

        static string ListPage(IEnumerable<Made> addons) => "<!DOCTYPE html><html><head><meta property=\"og:title\" content=\"Addons - Peripeteia\" /><meta property=\"og:url\" content=\"" + ModDB.Addons + "\" /></head><body>"
            + string.Concat(addons.Select(a => ListRow("/games/peripeteia/addons/" + a.Page, a.Name, a.Changed, a.About))) + GameBox;

        static string OwnPage(Made a, string more = "") => $@"<!DOCTYPE html><html><head>
            <meta property=""og:title"" content=""{Html(a.Name)} addon"" />
            <meta property=""og:type"" content=""article"" />
            <meta property=""og:image"" content=""https://media.moddb.com/images/downloads/1/324/1/x.png"" />
            <meta property=""og:description"" content=""{Cut(a.About)}"" />
            <meta property=""og:url"" content=""{AddonPage}{a.Page}"" /></head><body>
            <span class=""heading"">Something else</span>
            <p id=""downloadsummary"">{Html(a.About)}{more}</p><div id=""downloaddescription""><h5>Filename</h5> <span class=""summary"">what the author writes.zip</span></div>
            <div class=""normalbox menubox"" id=""downloadsinfo"">
                <span class=""options""><a href=""/games/peripeteia/addons/add/#downloadsform"" title=""Add addon"">Add addon</a></span>
                <span class=""heading"">{Html(a.Name)}</span>
                <div class=""row clear""><h5>Location</h5>
                    <span class=""summary""><a href=""/games"">Games</a> : <a href=""/games/peripeteia"">Peripeteia</a></span></div>
                {(a.File == null ? "" : $@"<div class=""row clear""><h5>Filename</h5>
                    <span class=""summary"">
                        {Html(a.File)}                      </span></div>")}
                <div class=""row clear""><h5>Uploader</h5>
                    <span class=""summary"">
                        <a href=""/members/x"">{Html(a.Author)}</a>                      </span></div>
                <div class=""row clear""><h5>Added</h5>
                    <span class=""summary"">
                        <time datetime=""{a.Added}"">Nov 23rd, 2026</time>                       </span></div>
                {(a.Changed.Substring(0, 10) == a.Added.Substring(0, 10) ? "" : $@"<div class=""row clear""><h5>Updated</h5>
                    <span class=""summary"">
                        <time datetime=""{a.Changed}"">Dec 22nd, 2026</time>                     </span></div>")}
                <div class=""row clear""><h5>MD5 Hash</h5>
                    <span class=""summary"">
                        {a.Md5}                     </span></div>
            </div>" + GameBox;

        static Made Now(string name, string file = null, string md5 = null) => new Made { Name = name, File = file ?? name.Replace(' ', '_') + ".zip", Md5 = md5 ?? "md5 of " + name.ToLowerInvariant() };

        static string SavedAddons => Path.Combine(Store.Folder, "addons.json");

        /// <summary>A manager that hasn't seen anything of ModDB.</summary>
        static KnownAddons New()
        {
            File.Delete(SavedAddons);
            return KnownAddons.Load();
        }

        /// <summary>The player clicks "Check for updates".</summary>
        /// <param name="all">Everything that ModDB has.</param>
        static void Look(KnownAddons addons, params Made[] all) => Is(addons.LearnPage(ModDB.Updates, ListPage(all)), "that was the list");

        /// <summary>The player opens the addon's own page.</summary>
        static void Open(KnownAddons addons, Made addon) => Is(!addons.LearnPage(AddonPage + addon.Page, OwnPage(addon)), "that was not the list");

        /// <summary>A manager that has read all these pages.</summary>
        static KnownAddons Knowing(params Made[] addons)
        {
            var known = New();
            foreach (var addon in addons) Open(known, addon);
            return known;
        }

        /// <summary>An installed mod that is only on paper.</summary>
        /// <param name="unpacked">The day when that was. null when nobody knows how it came here.</param>
        static Mod Have(string name, string version = "1.0", string guid = null, string dll = "dll", string file = "x.dll", string unpacked = null) =>
            new Mod
            {
                Path = @"C:\" + file, Relative = file, On = true, Unpacked = unpacked != null, Since = unpacked == null ? default : DateTime.Parse(unpacked),
                Plugins = new List<Plugin> { new Plugin { File = @"C:\" + file, Guid = guid ?? "its." + name, Name = name, Version = version, Md5 = dll } }
            };

        static void Test_Pages_of_ModDB()
        {
            string rows = ListRow("/games/peripeteia/addons/maries-wardrobe", "Marie's \"Wardrobe\" & more", "2026-12-20T09:31:28+00:00", " Change Marie's\n outfit <now>. ")
                + ListRow("https://www.moddb.com/games/peripeteia/addons/plain", "Plain", "2026-12-19T00:00:00+00:00", null, null)
                + ListRow("/games/peripeteia/news/news", "News", "2026-12-19T00:00:00+00:00", "x", "https://media.moddb.com/images/articles/1/2/x.png")
                + ListRow("/games/another-game/addons/other", "Other", "2026-12-19T00:00:00+00:00", "x")
                + ListRow("https://evil.example/games/peripeteia/addons/evil", "Evil", "2026-12-19T00:00:00+00:00", "x");
            // a browser writes a page down a little different from how it came
            foreach (var html in new[] { rows, rows.Replace(" />", ">").Replace("&#39;", "'") })
            {
                var list = ModDB.List(html);
                Same("Marie's \"Wardrobe\" & more|Plain", string.Join("|", list.Select(a => a.Name)));
                Same($"{AddonPage}maries-wardrobe {AddonPage}plain", string.Join(" ", list.Select(a => a.Page)));
                Same("Change Marie's outfit <now>.", list[0].About);
                Same(AddonPicture + "1/crop_120x90/x.png", list[0].Picture);
                Same("2026-12-20T09:31:28+00:00", list[0].Changed);
                Is(list[1].About == null && list[1].Picture == null && list[0].File == null, "should have left it out");
                Is(ModDB.Own(html) == null, "a list isn't about one addon");
            }

            var made = new Made { Name = "Marie's Wardrobe", File = "Mod & more-1.0.zip", Md5 = "ABC1", About = "Change Marie's outfit in the game and wear what other players have made. It is all quite easy.", Author = "Some One", Changed = "2026-12-05T10:00:00+00:00" };
            foreach (var html in new[] { OwnPage(made), OwnPage(made, " <a href=\"#\" class=\"more\">Read more</a>").Replace(" />", ">") })
            {
                var own = ModDB.Own(html);
                Same($"Marie's Wardrobe|{AddonPage}maries-wardrobe|https://media.moddb.com/images/downloads/1/324/1/x.png|{made.About}", string.Join("|", own.Name, own.Page, own.Picture, own.About));
                Same("Mod & more-1.0.zip|abc1|Some One|2026-12-05T10:00:00+00:00", string.Join("|", own.File, own.Md5, own.Author, own.Changed));
                Is(ModDB.List(html).Count == 0, "an addon's page isn't a list");
            }
            made.Changed = "2026-12-01T18:00:00+00:00";
            Same(made.Added, ModDB.Own(OwnPage(made)).Changed);                             // on its first day there is no line about the change
            Is(ModDB.List("").Count == 0 && ModDB.Own("") == null && ModDB.Own("<div id=\"downloadsinfo\">").File == null, "nothing there");
        }

        static void Test_The_feed()
        {
            string Item(string name, string page, string picture, string about = "") => $"<item><title>{name}</title><link>{AddonPage}{page}</link><description><![CDATA[<img src=\"{picture}\" /><br />{about}]]></description>"
                + (picture == null ? "" : $"<enclosure url=\"{picture}\" length=\"0\" type=\"image/gif\" /><media:content url=\"{picture}\"><media:title type=\"plain\">{name}</media:title><media:description type=\"plain\">{about}</media:description></media:content>") + "</item>";
            Action<Stream> Feed(params string[] items) => Answer("200 OK", System.Text.Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?><rss version=\"2.0\" xmlns:media=\"http://search.yahoo.com/mrss/\"><channel><title>Addon files RSS feed &#45; Peripeteia - ModDB</title>"
                + string.Concat(items) + "</channel></rss>"));
            void Load() => KnownAddons.Load().LoadFeed().Wait();                              // everything as after a new start
            Addon Known(string page) => KnownAddons.Load().At(AddonPage + page);
            void Later(double hours)
            {
                string text = File.ReadAllText(SavedAddons), later = Regex.Replace(text, @"(?<=""feedTime"": )\d+", m => (long.Parse(m.Value) - TimeSpan.FromHours(hours).Ticks).ToString());
                Is(later != text, "there is no time in the file");
                File.WriteAllText(SavedAddons, later);
            }

            var newest = Feed(Item("New", "new", AddonPicture + "4/thumb_620x2000/n.png"), Item("GUN PACK", "gun-pack", AddonPicture + "3/thumb_620x2000/better.gif"));
            ModDB.Feed = Serve(
                Feed(Item("Marie&#39;s Wardrobe", "maries-wardrobe", AddonPicture + "2/thumb_620x2000/mw.png", "Change Marie&#39;s\n outfit &amp; more. "), Item("GUN PACK", "gun-pack", AddonPicture + "3/thumb_620x2000/g.gif"),
                    Item("Elsewhere", "elsewhere", "https://evil.example/downloads/x.gif"), Item("Without", "without", null), "<item><title>No page</title></item>", "<item><title></title><link>https://www.moddb.com/x</link></item>"),
                Answer("200 OK", System.Text.Encoding.UTF8.GetBytes("<!DOCTYPE html><title>Just a moment...")),
                newest, newest, Answer("503 Service Unavailable"));
            New();
            Load();
            Same("Marie's Wardrobe|" + AddonPicture + "2/crop_120x90/mw.png|Change Marie's outfit & more.", Known("maries-wardrobe") is var a ? $"{a.Name}|{a.Picture}|{a.About}" : null);
            Same(AddonPicture + "3/crop_120x90/g.gif", Known("gun-pack").Picture);
            Is(Known("gun-pack").About == null && Known("elsewhere").Picture == null && Known("without").Picture == null, "nothing there");
            Same("4 addons", KnownAddons.Load().Addons.Count + " addons");
            Is(KnownAddons.Load().Looked == null && Known("gun-pack").Changed == null, "the feed says nothing about updates");
            var mod = Have("Gun Pack", unpacked: "2026-11-01");
            Is(KnownAddons.Load().Of(mod).AgeOf(mod) == Age.Unknown, "so the manager doesn't say anything about them");

            Later(2.9);
            Load();
            Same("1 questions", asked.Count + " questions");                                // three hours have to pass
            Later(0.2);
            Load();
            Is(asked.Count == 2 && Known("gun-pack") != null, "a web page instead of the feed");
            Load();
            Same("3 questions", asked.Count + " questions");
            Same(AddonPicture + "3/crop_120x90/better.gif", Known("gun-pack").Picture);
            Is(Known("new") != null && Known("maries-wardrobe").About != null, "an addon stays known when it's no longer one of the ten newest");
            Later(4);
            Load();
            Load();
            Same("4 questions", asked.Count + " questions");                                // the three hours also count when nothing was new
            Later(4);
            Load();                                                                         // ModDB has a problem
            Load();                                                                         // no internet
            Is(Known("new") != null, "should have kept them");
            Later(-100);
            ModDB.Feed = Serve(newest);
            Load();
            Same("1 questions", asked.Count + " questions");                                // the clock was wrong
            Is(asked[0].Contains("User-Agent: PeripeteiaModManager/"), "asked: " + asked[0]);
        }

        static void Test_Checking_for_updates()
        {
            Made one = Now("One", "One-1.0.zip"), two = Now("Two", "Two-1.0.zip"), three = Now("Three", "Three-1.0.zip");
            var addons = New();
            Mod before = Have("One", unpacked: "2026-11-20"), after = Have("Two", unpacked: "2026-12-05"), somehow = Have("Three");
            string Ages() => string.Join(" ", new[] { before, after, somehow }.Select(m => addons.Of(m)?.AgeOf(m).ToString() ?? "nothing"));
            Same("nothing nothing nothing", Ages());
            Is(addons.Looked == null, "never looked");

            // ModDB's list only has the day of the last change
            Look(addons, three, two, one);
            Same("Changed Unchanged Unknown", Ages());
            addons = KnownAddons.Load();
            Same("Changed Unchanged Unknown", Ages());
            Is(DateTime.Now - addons.Looked < TimeSpan.FromMinutes(1) && addons.Looked <= DateTime.Now, "when it looked");

            // the addon's own page knows better
            foreach (var addon in new[] { one, two, three }) Open(addons, addon);
            Same("Current Current Current", Ages());
            Look(addons, three, two, one);
            Same("Current Current Current", Ages());
            Same("Somebody It is good.", addons.Of(before).Author + " " + addons.Of(before).About);

            // a new version, also for the mod that nobody knows anything about: it was the newest one until now
            foreach (var addon in new[] { one, two, three })
            {
                addon.File = addon.Name + "-1.0.1.zip";
                addon.Md5 = "new";
                addon.Changed = "2026-12-06T08:00:00+00:00";
            }
            Look(addons, three, two, one);
            Same("Changed Changed Changed", Ages());
            Is(addons.Of(before).NewerThan(before) == null, "the list has no versions");
            Open(addons, one);
            Same("Outdated Changed Changed", Ages());
            Same("1.0.1", addons.Of(before).NewerThan(before));
            Look(addons, three, two, one);
            Same("Outdated Changed Changed", Ages());

            // the player updates it, by hand
            after = Have("Two", "1.0.1", unpacked: "2026-12-07");
            Same("Outdated Unchanged Changed", Ages());
            somehow = Have("Three", "1.0.1");
            Same("Outdated Unchanged Unknown", Ages());
            Open(addons, three);
            Same("Outdated Unchanged Current", Ages());
            // and another version comes before the player has done something about the first
            one.File = "One-1.0.2.zip";
            one.Changed = "2026-12-08T08:00:00+00:00";
            Look(addons, three, two, one);
            Same("Outdated Unchanged Current", Ages());
            Is(addons.Of(before).NewerThan(before) == null, "1.0.1 isn't the newest any more");

            // a new addon comes, another one goes and comes back
            Look(addons, Now("Four"), two, one);
            Same("Outdated Unchanged nothing", Ages());
            Same("Two One Four", string.Join(" ", addons.Offered.Select(a => a.Name)));
            Same("Two One Four", string.Join(" ", KnownAddons.Load().Offered.Select(a => a.Name)));
            Look(addons, Now("Four"), three, two, one);
            Same("Outdated Unchanged Current", Ages());

            // an old page, from before the last change
            two.Changed = "2026-12-09T08:00:00+00:00";
            Look(addons, two, three, one, Now("Four"));
            Same("Outdated Changed Current", Ages());
            two.Changed = "2026-12-06T08:00:00+00:00";
            Look(addons, three, two, one, Now("Four"));
            Same("Outdated Changed Current", Ages());
        }

        static void Test_Lists_with_a_part_of_the_addons()
        {
            Made one = Now("One"), two = Now("Two");
            var addons = New();
            string Known() => string.Join(" ", addons.Addons.Select(a => a.Name + (a.Gone ? "-" : ""))) + (addons.Looked == null ? "" : " looked");
            foreach (var part in new[] { "?filter=t&kw=one", "?sort=dateup-desc&filter=t", "/page/2", "/page/2?sort=dateup-desc", "/one" })
                Is(!addons.LearnPage(ModDB.Addons + part, ListPage(new[] { one })), "not all addons: " + part);
            Same("One", Known());
            foreach (var whole in new[] { "", "/", "?sort=dateup-desc", "?sort=name-asc" })
            {
                addons = New();
                Is(addons.LearnPage(ModDB.Addons + whole, ListPage(new[] { two, one })), "all addons: " + whole);
                Same("Two One looked", Known());
            }
            Look(addons, one);
            Same("Two- One looked", Known());

            // when there are too many for one page, only ModDB's order by the last change is good for finding updates
            var many = Enumerable.Range(1, ModDB.MostInList).Select(i => Now("Number " + i)).ToArray();
            addons = Knowing(one, two);
            Is(!addons.LearnPage(ModDB.Addons, ListPage(many)), "an old addon with an update is on the next page");
            Look(addons, many);
            Same($"{many.Length + 2} addons, 0 gone", $"{addons.Addons.Count} addons, {addons.Addons.Count(a => a.Gone)} gone");

            // ModDB shows something else
            addons = New();
            Is(!addons.LearnPage(ModDB.Updates, "<!DOCTYPE html><title>Just a moment...</title>"), "nothing there");
            Same("", Known());
            Is(File.ReadAllText(Store.LogFile).Contains("No addons in ModDB's list"), "should be in the log");
        }

        static void Test_Changes_on_the_first_day()
        {
            // on that day an addon's own page doesn't say that it was changed, only the list does
            var made = Now("Glider", "Glider-1.0.zip");
            made.Added = made.Changed = DateTime.UtcNow.AddHours(-10).ToString("yyyy-MM-ddTHH:mm:ss+00:00");
            var mod = Have("Glider");
            var addons = Knowing(made);
            string Age() => addons.Of(mod).AgeOf(mod).ToString();
            Same("Current", Age());
            void Change(double hours)
            {
                made.Changed = DateTime.UtcNow.AddHours(hours).ToString("yyyy-MM-ddTHH:mm:ss+00:00");
                Look(addons, made);
            }
            Change(-2);
            Same("Current", Age());                                                         // the manager has read the page after that change
            Change(1);
            Same("Changed", Age());                                                         // but not after this one

            addons = Knowing(made);
            made.Md5 = "two";                                                               // uploaded once more, and the page has the same time
            Open(addons, made);
            Same("two", KnownAddons.Load().Addons.Single().Md5);
        }

        static void Test_Outdated()
        {
            const string day = "2026-12-01T10:00:00+00:00";
            // the version in the name of the file, or else of the addon, against the mod's own
            foreach (var line in new[] { "Current 1.2.0 Mod-1.2.0.zip", "Current 1.2.0 Mod-1.2.zip", "Current 1.2.0 Mod_v1.2.0.7z", "Current 1.2.0 Mod-1.2.0.1.zip", "Current 1.2.0-beta Mod-1.2.0-beta.rar", "Current 1.2.0.5 Mod-1.2.0.zip",
                "Outdated 1.2.0 Mod-1.2.1.zip", "Outdated 1.9.0 Mod-1.10.zip", "Outdated 1.2.0 1.3_Mod.zip", "Newer 1.2.1 Mod-1.2.0.zip", "Unknown 1.2.0 Mod.zip", "Unknown 1.2.0 MOD.1.zip", "Unknown 1.2.0 Mod2.zip" })
            {
                var part = line.Split(' ');
                Same(line, $"{new Addon { Name = "Mod", Page = AddonPage + "mod", File = part[2], Md5 = "a", Changed = day, Read = day }.AgeOf(Have("Mod", part[1]))} {part[1]} {part[2]}");
            }
            var addon = new Addon { Name = "Mod v1.3", Page = AddonPage + "mod", File = "Mod.zip", Md5 = "a", Changed = day, Read = day };
            void Check(Age age, string update, Mod mod, string why)
            {
                Is(addon.AgeOf(mod) == age, $"{why}: {addon.AgeOf(mod)}");
                Same(update ?? "none", addon.NewerThan(mod) ?? "none");
            }
            Check(Age.Outdated, "1.3", Have("Mod", "1.2"), "the addon's name has the version");

            // the manager installed it: then the file counts, whatever the numbers say
            void Got(string file, bool pack = false, bool byHand = false) => addon.Parts = new List<Part> { new Part { Guid = "ITS.MOD", Dll = "dll", File = file, Pack = pack, ByHand = byHand } };
            Got("a");
            Check(Age.Current, "1.3", Have("Mod", "1.2"), "the same file");
            Got("b");
            Check(Age.Outdated, null, Have("Mod", "1.3"), "another file with the same number");
            Check(Age.Current, null, Have("Mod", "1.3", dll: "other"), "the player has put another DLL there");
            Got("b", pack: true);
            Check(Age.Outdated, null, Have("Mod", "1.2"), "from a file with several mods, whose number means something else");

            // installed by hand, and there is no number: it was there before ModDB got another file
            addon.Name = "Mod";
            Got("a", byHand: true);
            Check(Age.Unknown, null, Have("Mod"), "could be any version");
            Check(Age.Unchanged, null, Have("Mod", unpacked: "2026-12-02"), "or not so old");
            Check(Age.Changed, null, Have("Mod", unpacked: "2026-11-30"), "or too old");
            Got("b", byHand: true);
            Check(Age.Outdated, null, Have("Mod"), "ModDB has another file now");
            Check(Age.Unknown, null, Have("Mod", dll: "other"), "but this one is new here");
            addon.File = "Mod-1.0.zip";
            Check(Age.Current, null, Have("Mod", unpacked: "2026-11-30"), "numbers say it better");
            Check(Age.Newer, null, Have("Mod", "1.1", unpacked: "2026-11-30"), "a test version, for example");

            // ModDB has changed it after the manager has read its page
            addon.Changed = "2026-12-10T10:00:00+00:00";
            Check(Age.Changed, null, Have("Mod"), "it was the newest until then");
            Check(Age.Unknown, null, Have("Mod", "1.1"), "perhaps ModDB has just this one now");
            Check(Age.Changed, null, Have("Mod", "1.1", unpacked: "2026-12-09"), "ModDB has something newer");
            Check(Age.Unchanged, null, Have("Mod", "1.1", unpacked: "2026-12-11"), "it came after that change");
            Check(Age.Outdated, null, Have("Mod", "0.9", unpacked: "2026-12-11"), "outdated stays outdated, but nobody knows the newest version");
            Got("b");
            addon.File = "Mod.zip";
            Check(Age.Outdated, null, Have("Mod"), "another file than the one that ModDB had before");
            Got("a");
            Check(Age.Changed, null, Have("Mod"), "the same one, but that was before");

            addon.Read = addon.Changed;
            addon.File = "Mod-1.0.zip";
            addon.Parts.Clear();
            Check(Age.Outdated, "1.0", Have("Mod", "0.9"), "in the normal place");
            addon.Page = "https://www.moddb.com/mods/mod/downloads/mod-10";
            Check(Age.Unknown, "1.0", Have("Mod", "0.9"), "here a new version would be on another page");
            addon.Page = AddonPage + "mod";
            addon.Changed = addon.Read = "no time";
            addon.File = "Mod.zip";
            Check(Age.Unknown, null, Have("Mod", unpacked: "2026-12-01"), "ModDB writes it in a new way");
        }

        static void Test_When_a_mod_came_here()
        {
            var start = DateTime.UtcNow.AddSeconds(-3);
            DateTime made = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc), before = made.AddDays(-30);
            var file = InGame("BepInEx/plugins/Slide/Slide.dll");
            string Shown() => Mod.In(game).Single() is var mod ? mod.Main.Version + (mod.Since > start ? " now" : mod.Since.ToString(" MM-dd")) + (mod.Unpacked ? " unpacked" : "") : null;
            string Release(string version)
            {
                Plugin(version + "/BepInEx/plugins/Slide/Slide.dll", "a", version);
                File.SetLastWriteTimeUtc(At(version + "/BepInEx/plugins/Slide/Slide.dll"), made);
                return Zip(version);
            }
            ZipFile.ExtractToDirectory(Release("1.0"), game.Folder);                        // the player unpacks it
            Same("1.0 now unpacked", Shown());

            File.SetCreationTimeUtc(file, before);                                          // a newer one was written over it, or it was made here
            Same("1.0 11-01", Shown());
            File.SetCreationTimeUtc(file, made.AddMinutes(-1));
            Same("1.0 11-01", Shown());

            // the manager puts a new one there. Windows would give it the old time back
            File.SetCreationTimeUtc(file, before);
            Install(Release("1.1"));
            Same("1.1 now unpacked", Shown());
            Mod.In(game).Single().Switch(game, false);
            Same("1.1 now unpacked", Shown());

            // a file that has been on this PC for a while
            var old = Release("1.2");
            File.SetCreationTimeUtc(old, made.AddDays(10));
            File.SetLastWriteTimeUtc(old, made.AddDays(9));
            Install(old);
            Same("1.2 11-11 unpacked", Shown());
            File.SetLastWriteTimeUtc(old, made.AddDays(12));                                // a browser has written over an older one
            Install(old);
            Same("1.2 11-13 unpacked", Shown());
            Directory.SetCreationTimeUtc(At("1.2"), made.AddDays(20));                      // the folder that the player has unpacked
            Directory.SetLastWriteTimeUtc(At("1.2"), made.AddDays(5));
            Install(At("1.2"));
            Same("1.2 11-21 unpacked", Shown());
        }

        static void Test_Linux_when_a_mod_came_here()
        {
            // Wine says that a file was made when its author wrote it. That something about it changed now is all that shows when it was unpacked
            var start = DateTime.UtcNow.AddSeconds(-3);
            var made = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);
            var addons = New();
            string Shown()
            {
                var mods = Mod.In(game);
                addons.RecallTime(mods);
                return string.Join(", ", mods.Select(m => m.Main.Name + (m.Since > start ? " now" : m.Since.ToString(" MM-dd")) + (m.Unpacked ? " unpacked" : "")));
            }
            void Times(string file, DateTime time)
            {
                File.SetLastWriteTimeUtc(file, time);
                File.SetCreationTimeUtc(file, time);
            }
            void Get(string file)       // what the window does with a file
            {
                using (var package = Package.Open(file))
                {
                    package.Install(game);
                    foreach (var mod in Mod.In(game)) Times(mod.Main.File, made);       // Linux doesn't keep the time that the manager gives them
                    addons.RememberTime(package.Mods, package.Since);
                }
            }
            Plugin("Peripeteia/BepInEx/plugins/Slide/Slide.dll", "a", "1.0", "Slide");
            Times(InGame("BepInEx/plugins/Slide/Slide.dll"), made);
            Plugin("Peripeteia/BepInEx/plugins/Loose.dll", "b", "1.0", "Loose");
            Times(InGame("BepInEx/plugins/Loose.dll"), made);
            Same("Loose 11-01, Slide 11-01", Shown());
            OnLinux(() =>
            {
                Same("Loose 11-01, Slide now unpacked", Shown());       // moving a file counts too, so nobody knows about a loose one
                Is(Linux.Changed(At("nowhere")) == null, "nothing there");

                Plugin("new/BepInEx/plugins/Slide/Slide.dll", "a", "1.1", "Slide");
                Times(Zip("new"), made.AddDays(12));                    // a download from back then
                Get(At("new.zip"));
                Same("Loose 11-01, Slide 11-13 unpacked", Shown());
                addons = KnownAddons.Load();
                Same("Loose 11-01, Slide 11-13 unpacked", Shown());
                Directory.SetLastWriteTimeUtc(At("new"), made);
                Directory.SetCreationTimeUtc(At("new"), made);
                Get(At("new"));                                         // a folder that was unpacked just now
                Same("Loose 11-01, Slide now unpacked", Shown());
                Same("1", addons.Came.Count.ToString());

                Times(At("new.zip"), made.AddDays(12));
                Get(At("new.zip"));
                Plugin("Peripeteia/BepInEx/plugins/Slide/Slide.dll", "a", "1.2", "Slide");       // the player writes another one over it
                Times(InGame("BepInEx/plugins/Slide/Slide.dll"), made);
                Same("Loose 11-01, Slide now unpacked", Shown());
            });
            addons = New();
            using (var package = Package.Open(At("new.zip"))) addons.RememberTime(package.Mods, package.Since);
            Is(addons.Came == null, "Windows doesn't need that");
        }

        static void Test_Update_of_a_file_without_a_version()
        {
            Made plain = Now("Gun Pack", "GUN_PACK.1.zip", "first"), other = Now("Other", "Other.zip");
            var addons = New();
            var mod = Have("GunPack");
            string Age() => addons.Of(mod).AgeOf(mod).ToString();
            void Visit(bool own)
            {
                Look(addons, plain, other);
                if (own) Open(addons, plain);
                addons.Remember(new[] { mod });
            }
            Visit(false);
            Same("Unknown", Age());
            Visit(true);
            Same("Unknown", Age());                                                         // could be any version, but the manager remembers which file ModDB had
            plain.Md5 = "second";
            plain.Changed = "2026-12-02T10:00:00+00:00";
            addons = KnownAddons.Load();
            Visit(false);
            Same("Changed", Age());                                                         // it can't be the file that ModDB has now... 
            Visit(true);
            Same("Outdated", Age());                                                        // until the player does something about it

            mod = Have("GunPack", dll: "new one");                                          // by hand again
            Same("Unknown", Age());
            Visit(true);
            Same("Unknown", Age());
            addons.Installed(addons.Of(mod), "second", new[] { mod }, new string[0], false);     // with the manager
            Same("Current", Age());
            plain.Md5 = "third";
            plain.Changed = "2026-12-03T10:00:00+00:00";
            Visit(false);
            Same("Changed", Age());
            Visit(true);
            Same("Outdated", Age());

            plain.Md5 = "fourth";                                                           // the player gets it before the manager has read its page
            plain.Changed = "2026-12-04T10:00:00+00:00";
            mod = Have("GunPack", dll: "newest", unpacked: "2026-12-05");
            Visit(false);
            Same("Unchanged", Age());
            Visit(true);
            Same("Unchanged", Age());

            var one = Now("One", "One-1.0.zip");                                            // for the author of a mod, who has the next version already
            mod = Have("One", "2.0");
            Look(addons, one);
            Open(addons, one);
            addons.Remember(new[] { mod });
            Same("Newer", Age());
            one.Changed = "2026-12-05T10:00:00+00:00";
            Look(addons, one);
            Same("Unknown", Age());
        }

        static void Test_Summaries()
        {
            const string whole = "Play it in other languages. Click the flag on the main menu of the game, and that's really all you have to do.";
            var made = Now("Languages");
            var addons = New();
            string Known() => KnownAddons.Load().At(AddonPage + "languages").About + " / " + (addons.At(AddonPage + "languages").Author ?? "nobody");
            made.About = whole;
            Look(addons, made);
            Same(whole.Substring(0, 60) + "... / nobody", Known());                         // the beginning is better than nothing
            Open(addons, made);
            Same(whole + " / Somebody", Known());
            Look(addons, made);
            Same(whole + " / Somebody", Known());
            made.About = "Now it speaks more languages, and all of the notes and signs in the levels are translated, too.";
            Look(addons, made);
            Same(made.About.Substring(0, 60) + "... / Somebody", Known());                  // another summary
            made.Author = "Another";
            made.Changed = "2026-12-02T10:00:00+00:00";
            Open(addons, made);
            Same(made.About + " / Another", Known());
        }

        static void Test_Saved_addons()
        {
            // from the version with the mod list
            File.WriteAllText(SavedAddons, "{\"addons\":[{\"about\":\"x\",\"mods\":[\"a.b\"],\"name\":\"One\",\"page\":\"" + AddonPage + "one\",\"picture\":\"" + AddonPicture + "1/crop_120x90/x.png\"}],\"feedTime\":639337440440292974}");
            var addons = KnownAddons.Load();
            Same("One x 0", addons.Addons.Single() is var a ? $"{a.Name} {a.About} {a.Parts.Count}" : null);
            Is(addons.Looked == null, "that version never looked");
            foreach (var damaged in new[] { "{\"addons\": [", "", "null", "{}" })
            {
                File.WriteAllText(SavedAddons, damaged);
                Same("0", KnownAddons.Load().Addons.Count + "");
            }
        }

        /// <summary>ModDB's list with everything around it that the manager looks at when it comes from a file.</summary>
        static string SavedList(IEnumerable<Made> addons, string search = "", string category = "", string game = "peripeteia", string pages = "") =>
            ListPage(addons).Replace("<body>", $@"<body><form action=""https://www.moddb.com/search"" name=""searchform""><input name=""q"" value=""x"" /><option value=""1"" selected=""selected"">x</option></form>
                <form action=""https://www.moddb.com/games/{game}/addons"" name=""filterform"" class=""filter filterauto clear"" method=""get""><input type=""hidden"" name=""filter"" value=""t"" />
                <input type=""search"" name=""kw"" maxlength=""50"" value=""{search}"" placeholder=""Search"" size=""40""  /> <select name=""category"">
                <option value=""""{(category == "" ? " selected=\"selected\"" : "")}>Type</option><option value=""126""{(category == "126" ? " selected=\"selected\"" : "")}>HUD</option></select> </form>{pages}") + "</body>\n</html>";

        /// <summary>The way Chromium writes a page into one file. All others do it much the same.</summary>
        static string OneFile(string html)
        {
            const string border = "----MultipartBoundary--x9----";
            var text = new System.Text.StringBuilder();
            int line = 0;
            foreach (byte b in System.Text.Encoding.UTF8.GetBytes(html))
            {
                var letter = b == '=' || b > 126 ? $"={b:X2}" : ((char)b).ToString();
                if (b == '\n') line = 0;
                else if ((line += letter.Length) > 75) { text.Append("=\r\n"); line = letter.Length; }
                text.Append(b == '\n' ? "\r\n" : letter);
            }
            return $"From: <Saved by Blink>\r\nSnapshot-Content-Location: https://www.moddb.com/x\r\nContent-Type: multipart/related;\r\n\ttype=\"text/html\";\r\n\tboundary=\"{border}\"\r\n\r\n\r\n--{border}\r\nContent-Type: text/html\r\nContent-Transfer-Encoding: quoted-printable\r\n\r\n"
                + text + $"\r\n--{border}\r\nContent-Type: text/html\r\n\r\n<html>an ad</html>\r\n--{border}--\r\n";
        }

        static void Test_Saved_pages_of_every_browser()
        {
            Made one = Now("One"), two = Now("Two");
            one.About = "Schöne = große Mützen – 帽子";
            two.Changed = "2026-12-05T10:00:00+00:00";
            string whole = SavedList(new[] { two, one }), picture = AddonPicture + "1/crop_120x90/x.png";
            Same(ModDB.Updates, ModDB.ListOn(whole));
            string local = whole.Replace("href=\"/games", "href=\"https://www.moddb.com/games").Replace(" />", ">");     // that's how browsers write a page that is open
            var pages = new Dictionary<string, string>
            {
                { "as ModDB sent it.html", whole },
                { "chrome.html", local.Replace("<!DOCTYPE html>", "<!DOCTYPE html>\n<!-- saved from url=(0063)https://www.moddb.com/games/peripeteia/addons?sort=dateup-desc -->\n").Replace(picture, "./chrome_files/x.png") },
                { "Firefox – ü.htm", local.Replace(picture, "Firefox%20%E2%80%93%20%C3%BC-Dateien/x.png").Replace("<img src", "<img\n src").Replace("<a href", "<a\n href").Replace("<div class", "<div\n class").Replace(" alt=", "\n alt=") },
                { "one file.mhtml", OneFile(local) }, { "ONE.MHT", OneFile(local) },
            };
            Write("saved/chrome_files/x.png", "picture of chrome");
            Write("saved/Firefox – ü-Dateien/x.png", "picture of firefox");
            foreach (var page in pages)
            {
                Write("saved/" + page.Key, page.Value);
                string file = At("saved/" + page.Key);
                File.SetLastWriteTimeUtc(file, new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc));
                var addons = New();
                Is(SavedPage.Is(file) && addons.LearnSaved(file, SavedPage.Read(file)), "that is the list: " + page.Key);
                Same($"Two|{two.Changed}|One|{one.Changed}", string.Join("|", addons.Addons.Select(a => a.Name + "|" + a.Changed)));
                Same($"{AddonPage}one {one.About}", addons.Addons[1].Page + " " + addons.Addons[1].About);
                Same("2026-12-06 12:00", addons.Looked.Value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm"));
                bool own = page.Value.Contains("chrome_files") || page.Value.Contains("Dateien");
                Same(own ? null : picture, addons.Addons[1].Picture);
                if (own) Same("picture of " + (page.Key[0] == 'c' ? "chrome" : "firefox"), File.ReadAllText(Pictures.Kept(AddonPage + "one")));
            }
            Is(Pictures.Kept(AddonPage + "three") == null, "nobody has that one");
            Write("saved/x.mhtml", "not a page");
            Write("saved/y.mhtml", "boundary=\"x\"\r\n\r\n");
            Is(SavedPage.Read(At("saved/nowhere.html")) == null && SavedPage.Read(At("saved/x.mhtml")) == null && SavedPage.Read(At("saved/y.mhtml")) == null, "nothing in there");

            Write("secret.png", "x");
            Write("saved/a.png", "x");
            Is(SavedPage.Beside(At("saved/chrome.html"), "a.png") != null, "next to it");
            foreach (var bad in new[] { null, "", "../secret.png", "%2E%2E/secret.png", At("saved/a.png"), "file:///" + At("saved/a.png"), "//server/a.png", "a|b.png", "b.png", "chrome_files" })
                Is(SavedPage.Beside(At("saved/chrome.html"), bad) == null, "no picture: " + bad);
        }

        static void Test_Saved_pages_that_are_not_the_list()
        {
            Made one = Now("One"), two = Now("Two");
            two.Changed = "2026-12-05T10:00:00+00:00";
            var both = new[] { two, one };
            var addons = New();
            bool Take(string html, DateTime? time = null)
            {
                Write("page.html", html);
                if (time != null) File.SetLastWriteTimeUtc(At("page.html"), time.Value);
                return addons.LearnSaved(At("page.html"), SavedPage.Read(At("page.html")));
            }
            foreach (var other in new Dictionary<string, string>
            {
                { "a search", SavedList(both, search: "one") }, { "a category", SavedList(both, category: "126") }, { "another game", SavedList(both, game: "x") },
                { "cut off", SavedList(both).Replace("</html>", "") }, { "no addons", SavedList(new Made[0]) }, { "an addon's own page", OwnPage(one) + "</html>" },
                { "the last page", SavedList(both, pages: "<a href=\"/games/peripeteia/addons/page/1?sort=dateup-desc\">1</a>") }, { "asks for a human", "<!DOCTYPE html><title>Just a moment...</title></html>" }, { "nothing", "" }
            }) Is(!Take(other.Value), "not the list: " + other.Key);
            Same("0", addons.Addons.Count.ToString());
            Is(addons.Looked == null, "hasn't looked");

            // all are on it, in whatever order
            Is(Take(SavedList(both.Reverse())), "the whole list");
            // more than one page: only the order by the last change is good for finding updates
            var many = Enumerable.Range(1, ModDB.MostInList).Select(i => new Made { Name = "Number " + i, Changed = $"2026-12-{i:00}T10:00:00+00:00" }).ToArray();
            const string more = "<a href=\"https://www.moddb.com/games/peripeteia/addons/page/2\">2</a>";
            Is(!Take(SavedList(many, pages: more)), "sorted in another way");
            Is(Take(SavedList(many.Reverse(), pages: more)), "sorted by the last change");
            Same("0 gone", addons.Addons.Count(a => a.Gone) + " gone");

            // the time is when the page was saved, and an old one doesn't undo a newer one
            addons = New();
            Is(Take(SavedList(both), DateTime.UtcNow.AddDays(-3)), "a list");
            var looked = addons.Looked;
            Is(DateTime.Now - looked > TimeSpan.FromDays(2.9), "three days ago");
            Is(Take(SavedList(new[] { one }), DateTime.UtcNow.AddDays(-4)) && addons.Looked == looked && !addons.Addons.Any(a => a.Gone), "an older one");
            Is(Take(SavedList(new[] { one }), DateTime.UtcNow.AddDays(1)) && addons.Looked > looked && addons.Looked <= DateTime.Now && addons.Addons.Count(a => a.Gone) == 1, "a new one, from a clock that is wrong");
        }

        static void Test_Pictures_of_addons()
        {
            string Shown(string picture)
            {
                var addons = New();
                addons.LearnPage(ModDB.Addons, ListRow(AddonPage + "x", "X", "2026-12-01", "x", picture));
                return KnownAddons.Load().At(AddonPage + "x").Picture;
            }
            // the same one in all sizes
            foreach (var size in new[] { "cache/images/downloads/1/324/7/crop_120x90/a b.gif", "images/downloads/1/324/7/a b.gif", "cache/images/downloads/1/324/7/thumb_620x2000/a b.gif" })
                Same("https://media.moddb.com/cache/images/downloads/1/324/7/crop_120x90/a b.gif", Shown("https://media.moddb.com/" + size));
            foreach (var other in new[] { "https://media.moddb.com/images/games/1/75/74795/PeriScreenLogo.png", "https://evil.example/images/downloads/1/x.png", null })
                Is(Shown(other) == null, $"not an addon's picture: {other}");
        }

        static void Test_Addons_of_mods()
        {
            // a mod's name = an addon's name. That's all that ModDB's list has
            foreach (var pair in new[] { "Localization Framework=Peripeteia Localization Framework", "Dodge=Dodge Addon", "SlidingMod=Sliding Addon", "Peripeteia Versus=PERIPETEIA VERSUS",
                "Marie's Wardrobe=Maries Wardrobe", "Marie\u2019s Beret=Marie's Berets", "PT-BR=Peripeteia PT BR Mod", "PeripeteiaCheatMenu=Peripeteia Cheat Menu", "\u65e5\u672c\u8a9e=\u65e5\u672c\u8a9e Mod", "Night Vision=Night Vision v1.2",
                "Peripeteia Performance Fix=Performance Fixes", "Peripeteia Mod Configurator=[P.M.C] Peripeteia Mod Configurator", "Glass=Glasses", "Bosses=Boss",
                "Gun!=Gun Animator", "Overhaul!=Gunplay Overhaul", "Model Replacer!=el Replacer", "Peripeteia Mod!=Peripeteia Addon", "!=Peripeteia", "-!=-", "AK-47!=AK-74", "[ABC]!=[ABC]", "Bus!=Bu Ses" })
            {
                bool same = !pair.Contains("!=");
                var names = pair.Split(new[] { same ? "=" : "!=" }, StringSplitOptions.None);
                var seen = New();
                Look(seen, new Made { Name = names[1] });
                Is(seen.Of(Have(names[0], guid: "a.b")) != null == same, pair);
            }

            // the names of files, folders and guids help when the mod and its page are called something else
            var addons = Knowing(Now("Faster", "PeripeteiaPerf-1.2.0.zip"), Now("Back home after Outskirts", "EndingToHome.zip"),
                Now("COOLGUY GUN PACK", "COOLGUY_GUN_PACK.1.zip"), Now("Sliding Addon", "Sliding-1.0.zip"), Now("My Addon", "My.zip"), Now("Gone Addon"));
            addons.At(AddonPage + "gone-addon").Gone = true;
            string Found(Mod mod) => addons.Of(mod)?.Name ?? "none";
            Same("Faster", Found(Have("Performance Fix", file: "PeripeteiaPerf.dll")));
            Same("Back home after Outskirts", Found(Have("Some plugin", guid: "com.somebody.EndingToHome")));
            Same("COOLGUY GUN PACK", Found(Have("CGP", file: "CoolguyGunPack.dll")));
            var folder = Have("CGP");
            folder.IsFolder = true;
            folder.Path = @"C:\plugins\COOLGUY_GUN_PACK";
            Same("COOLGUY GUN PACK", Found(folder));
            Same("Sliding Addon", Found(Have("Slide", file: "SlidingMod.dll")));
            Same("none", Found(Have("Something", file: "My.dll")));                          // two letters say nothing
            Same("none", Found(Have("Gone")));

            // no doubt allowed
            addons = Knowing(Now("Cheat Menu"), Now("Peripeteia Cheat Menu"), Now("One", "Tools.zip"), Now("Two", "Tools.1.zip"));
            Same("Cheat Menu", Found(Have("cheat menu")));
            Same("none", Found(Have("CheatMenu")));
            Same("none", Found(Have("Tools")));
            addons = New();
            addons.LearnPage("https://www.moddb.com/games/another/addons/night-vision", OwnPage(Now("Night Vision")).Replace(AddonPage, "https://www.moddb.com/games/another/addons/"));
            Is(addons.Addons.Count == 1 && addons.Of(Have("Night Vision")) == null && !addons.Offered.Any(), "an addon for another game");
        }

        static void Test_Addon_that_a_mod_came_from()
        {
            Plugin("Peripeteia/BepInEx/plugins/A/A.dll", "Some.Body.A", "1.0", "Strange name");
            Plugin("Peripeteia/BepInEx/plugins/B/B.dll", "somebody.b", "1.0", "Dodge");
            Plugin("Peripeteia/BepInEx/plugins/C/C.dll", "somebody.c", "1.0", "Helper");
            Mod[] These(string guids) => Mod.In(game).Where(m => guids.Split(' ').Any(m.Has)).ToArray();
            string Shown(KnownAddons known) => string.Join(" ", Mod.In(game).OrderBy(m => m.Main.Guid).Select(m => known.Of(m) is Addon a ? a.Name + (a.AgeOf(m, known.PackOf(m)) is var age && age == Age.Current ? "" : ":" + age) : "-"));
            var addons = Knowing(Now("Dodge"), Now("First"), Now("Pack"), Now("Other"));
            void Install(string guids, string page, string md5, bool pack = false) => addons.Installed(addons.At(page == null ? null : AddonPage + page), md5, These(guids), new string[0], pack);
            Same("- Dodge:Unchanged -", Shown(addons));

            Install("somebody.b", null, "x");                                       // not from ModDB
            Install("somebody.b", "never-seen", "x");
            Same("- Dodge:Unchanged -", Shown(addons));
            Install("some.body.a", "first?x=1", "md5 of first");
            Same("First Dodge:Unchanged -", Shown(addons));
            Install("some.body.a somebody.b somebody.c", "pack", "md5 of pack", true);
            Same("First Dodge:Unknown Pack", Shown(addons));                        // only for the one that has no other
            Same("First Dodge:Unknown Pack", Shown(KnownAddons.Load()));
            Install("somebody.b", "other", "md5 of other");                         // not the Dodge that everyone knows
            Same("First Other Pack", Shown(addons));
            Install("somebody.b", "first", "md5 of first");                         // and then another one
            Same("Pack First Pack", Shown(addons));
            Install("somebody.b", "dodge", "a new file");                           // uploaded after the manager has read the page
            Same("Pack Dodge Pack", Shown(KnownAddons.Load()));

            Plugin("Peripeteia/BepInEx/plugins/C/C.dll", "somebody.c", "1.1", "Helper");        // the player has another version of it from somewhere
            Same("Pack Dodge -", Shown(addons));
            addons.At(AddonPage + "pack").Md5 = "newer";
            Same("Pack:Outdated Dodge -", Shown(addons));
        }

        static void Test_Age_of_a_mod_in_a_pack()
        {
            Plugin("Peripeteia/BepInEx/plugins/Dodge/Dodge.dll", "somebody.dodge", "1.1.0", "Dodge");
            Plugin("Peripeteia/BepInEx/plugins/Versus/Versus.dll", "somebody.versus", "1.2.5", "Versus");
            foreach (bool hasVersion in new[] { true, false })
            {
                Made dodge = Now("Dodge", hasVersion ? "Dodge-1.1.0.zip" : "Dodge.zip"), pack = Now("Versus", "Versus-1.2.5.zip");
                dodge.Changed = "2026-12-05T10:00:00+00:00";
                pack.Changed = "2026-12-10T10:00:00+00:00";
                var addons = New();
                string Ages() => string.Join(" ", Mod.In(game).OrderBy(m => m.Main.Guid).Select(m => addons.Of(m).AgeOf(m, addons.PackOf(m))));
                Look(addons, pack, dodge);
                Same("Unchanged Unchanged", Ages());                                // unpacked today
                Open(addons, pack);
                addons.Installed(addons.At(AddonPage + "versus"), "md5 of versus", Mod.In(game), new string[0], true);
                addons = KnownAddons.Load();
                Same("Unknown Current", Ages());                                    // its author could have taken an old Dodge
                dodge.Changed = "2026-12-20T10:00:00+00:00";
                Look(addons, dodge, pack);
                Same("Changed Current", Ages());                                    // the one in the pack is older than that, although it was installed today
                Open(addons, dodge);
                addons.Remember(Mod.In(game));
                Same(hasVersion ? "Current Current" : "Changed Current", Ages());   // its page says it, when there is a version
                dodge.File = dodge.File.Replace("1.1.0", "1.2.0");
                dodge.Md5 = "a newer one";
                dodge.Changed = "2026-12-21T10:00:00+00:00";
                Look(addons, dodge, pack);
                Same("Changed Current", Ages());
                Open(addons, dodge);
                Same("Outdated Current", Ages());
                addons.Installed(addons.At(AddonPage + "dodge"), "a newer one", Mod.In(game).Where(m => m.Has("somebody.dodge")).ToList(), new string[0], false);
                Same("Current Current", Ages());                                    // then the player gets it from its own page

                // the manager only knew the pack from the feed, which doesn't say when it was changed
                addons = New();
                addons.Addons.Add(new Addon { Name = "Versus", Page = AddonPage + "versus" });
                addons.Installed(addons.At(AddonPage + "versus"), "md5 of versus", Mod.In(game), new string[0], true);
                Look(addons, dodge, pack);
                Same("Unknown Unknown", Ages());
                dodge.Changed = DateTime.UtcNow.AddDays(1).ToString("yyyy-MM-ddTHH:mm:ss+00:00");
                Look(addons, dodge, pack);
                Same("Changed Unknown", Ages());                                    // whatever was in the pack, it's older than that
            }
        }

        static void Test_Addon_that_a_file_is_from()
        {
            var addons = Knowing(Now("One"), Now("Two"));
            string Source(string md5, string page = null) => addons.Source(md5, page)?.Name ?? "none";
            Same("One", Source("md5 of one"));                                      // wherever the player has got it
            Same("One", Source("md5 of one", AddonPage + "one"));
            Same("One", Source("md5 of one", AddonPage + "two"));                    // the file knows it best
            Same("Two", Source("a new one", AddonPage + "two"));
            Same("none", Source("something", "https://builds.bepinex.dev/projects/bepinex_be"));
            Same("none", Source("something"));
            Same("none", Source(null));                                             // a folder
            Look(addons, Now("Three"));
            Same("none", Source(null));                                             // one whose file nobody knows yet
        }

        static void Test_Skins_from_an_addon()
        {
            Wardrobe();
            MakeSkin("Peripeteia/BepInEx/plugins/MariesWardrobe/Skins/Red", "Another red");
            MakeSkin("new/Red", "Red beret");
            MakeSkin("new/Black", "Black beret");
            var addons = Knowing(Now("Beret collection"));
            var addon = addons.Addons.Single();
            Age Now_() => KnownAddons.Load().Addons.Single().AgeOf(Mod.In(game), Skin.In(Skin.Home(game, Mod.In(game))));
            Is(Now_() == Age.Unknown, "nothing from it is there");
            using (var package = Package.Open(Zip("new")))
            {
                package.Install(game);
                Same("Black,Red 2", string.Join(",", package.SkinFolders.Select(Path.GetFileName)));
                addons.Installed(addon, "md5 of beret collection", package.Mods, package.SkinFolders, false);
            }
            Is(Now_() == Age.Current, "just installed");
            var made = Now("Beret collection", md5: "newer");
            made.Changed = "2026-12-02T10:00:00+00:00";
            Look(addons, made);
            Is(Now_() == Age.Changed, "ModDB has changed something");
            Open(addons, made);
            Is(Now_() == Age.Outdated, "ModDB has a new file");
            Directory.Delete(InGame("BepInEx/plugins/MariesWardrobe/Skins/Black"), true);
            Is(Now_() == Age.Outdated, "one is still there");
            Directory.Delete(InGame("BepInEx/plugins/MariesWardrobe/Skins/Red 2"), true);
            Is(Now_() == Age.Unknown, "the player has removed them");
        }

        static void Test_The_managers_own_file()
        {
            Write("new/Peripeteia Mod Manager/PeripeteiaModManager.exe", "x");
            Write("new/Peripeteia Mod Manager/Mono.Cecil.dll", "x");
            Fails(() => Install(Zip("new")), "the manager itself");
            var addons = Knowing(Now("Peripeteia Mod Manager", "PeripeteiaModManager-1.0.0.1.zip"), Now("Other"));
            Same("Other", string.Join(" ", addons.Offered.Select(a => a.Name)));
            Same("1.0.0", addons.At(ModDB.Manager).Version);
            Is(addons.At(ModDB.Manager).IsManager && !addons.Offered.Single().IsManager, "which one is the manager");
        }

        static void Test_Marie_s_Wardrobe_that_was_never_seen()
        {
            var addons = New();
            var wardrobe = addons.Wardrobe();
            Same(Skin.WardrobePage + " Marie's Wardrobe", wardrobe.Page + " " + wardrobe.Name);
            Open(addons, Now("Marie's Wardrobe", "MariesWardrobe-1.0.6.zip"));
            Is(addons.Wardrobe() == wardrobe && wardrobe.Version == "1.0.6", "it's the same one");
        }

        static void Test_Text_from_the_internet()
        {
            var text = "<rss>\u00e4\u65e5" + new string('x', 5000);
            Same(text, Web.GetText(Serve(Answer("200 OK", System.Text.Encoding.UTF8.GetBytes(text)))).Result);
            Is(Broken(() => Web.GetText(Serve(Answer("404 Not Found"))).Wait()) && Broken(() => Web.GetText(Serve(Answer("503 Service Unavailable"))).Wait()), "a problem is not a text");
        }

        // ---------------------------------------------------------------- versions and texts

        static void Test_Versions()
        {
            var order = new[] { "", "0.9", "0.10", "1.0.0-test", "1.0", "1.0.1", "v1.2", "1.10.0", "2.0+abc" };
            for (int i = 0; i < order.Length; i++)
                for (int j = 0; j < order.Length; j++)
                    Is(Math.Sign(Versions.Compare(order[i], order[j])) == Math.Sign(i.CompareTo(j)), $"\"{order[i]}\" against \"{order[j]}\"");
            Is(Versions.Compare("1.2", "1.2.0") == 0 && Versions.Compare("1.0.0+a", "v1.0") == 0 && Versions.Compare(null, "") == 0, "same versions");
            foreach (var pair in new[] { "Mod-1.2.0=1.2.0", "Mod_v1.2=1.2", "MyMod1.10.3-beta=1.10.3", "PeripeteiaModManager-1.0.0.1=1.0.0", "1.2 Mod=1.2", "Mod 2=none", "GUN_PACK.1=none", "AK-47=none", "Mod=none", "=none" })
                Same(pair, pair.Split('=')[0] + "=" + (Versions.In(pair.Split('=')[0]) ?? "none"));
            Is(Versions.In(null) == null, "no name");
        }

        /// <summary>The folder with the manager's source code.</summary>
        static string Source()
        {
            var folder = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (folder != null && !File.Exists(Path.Combine(folder.FullName, "PeripeteiaModManager.csproj"))) folder = folder.Parent;
            Is(folder != null, "the source code is not there");
            return folder.FullName;
        }

        static void Test_Texts_are_translated()
        {
            // everything the manager can say: T("...") and new UserError("...") in the code, {my:T '...'} in the windows
            var said = new HashSet<string>();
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
                Same("05.12.2026", Texts.Day(new DateTime(2026, 12, 5)));
                var error = new UserError("{0} is a link to another place. Remove it by hand.", "x");
                Same("x is a link to another place. Remove it by hand.", error.Message);
                Same("x ist eine Verknüpfung zu einem anderen Ort. Entferne sie von Hand.", error.Shown);
                Is(File.ReadAllText(Store.LogFile).Contains("Installed: Slide {0} 1.1"), "the log should be in English");
            }
            finally { Texts.Now = Texts.Languages[0]; }
            Same("Dec 5, 2026", Texts.Day(new DateTime(2026, 12, 5)));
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
