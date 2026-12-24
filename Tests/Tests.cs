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
        static string Asked(string file, ListedMod wanted = null)
        {
            using (var package = Package.Open(file))
            {
                var present = Mod.In(game);
                package.KeepNewer(present);
                return string.Join(" ", package.Doubts(present, game.Classes(), wanted, file));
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

            var wanted = new ListedMod { Name = "Slide Addon", Guid = "slide", Version = "1.0", Md5 = "0123" };
            Same("This is not the Slide Addon 1.0 that was checked for the mod list. Its file was changed.", Asked(At("b.zip"), wanted));
            wanted.Version = "1.1";
            Same("", Asked(At("b.zip"), wanted));                               // the list doesn't know this version
            wanted.Version = "1.0";
            using (var md5 = System.Security.Cryptography.MD5.Create()) wanted.Md5 = " " + BitConverter.ToString(md5.ComputeHash(File.ReadAllBytes(At("b.zip")))).Replace("-", "");
            Same("", Asked(At("b.zip"), wanted));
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

        const string AddonPage = "https://www.moddb.com/games/peripeteia/addons/", AddonPicture = "https://media.moddb.com/cache/images/downloads/1/";

        /// <summary>What the manager reads from a page, see KnownAddons.Script.</summary>
        static string Seen(string name, string page, string picture, string about = null, string author = null) => $"{{\"name\":\"{name}\",\"page\":\"{page}\",\"picture\":\"{picture}\""
            + (about == null ? "" : $",\"about\":\"{about}\"") + (author == null ? "" : $",\"author\":\"{author}\"") + "}";

        static KnownAddons Knowing(params string[] seen)
        {
            File.Delete(Path.Combine(Store.Folder, "addons.json"));
            var addons = KnownAddons.Load();
            addons.LearnPage("[" + string.Join(",", seen) + "]");
            return addons;
        }

        static void Test_The_feed()
        {
            string Item(string name, string page, string picture, string about = "") => $"<item><title>{name}</title><link>{AddonPage}{page}</link><description><![CDATA[<img src=\"{picture}\" /><br />{about}]]></description>"
                + (picture == null ? "" : $"<enclosure url=\"{picture}\" length=\"0\" type=\"image/gif\" /><media:content url=\"{picture}\"><media:title type=\"plain\">{name}</media:title><media:description type=\"plain\">{about}</media:description></media:content>") + "</item>";
            Action<Stream> Feed(params string[] items) => Answer("200 OK", System.Text.Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?><rss version=\"2.0\" xmlns:media=\"http://search.yahoo.com/mrss/\"><channel><title>Addon files RSS feed &#45; Peripeteia - ModDB</title>"
                + string.Concat(items) + "</channel></rss>"));
            var saved = Path.Combine(Store.Folder, "addons.json");
            void Load() => KnownAddons.Load().LoadFeed().Wait();                              // everything as after a new start
            string Picture(string page, string name = null) => KnownAddons.Load().Picture(page == null ? null : AddonPage + page, null, name);
            void Later(double hours)
            {
                string text = File.ReadAllText(saved), later = Regex.Replace(text, @"(?<=""feedTime"": )\d+", m => (long.Parse(m.Value) - TimeSpan.FromHours(hours).Ticks).ToString());
                Is(later != text, "there is no time in the file");
                File.WriteAllText(saved, later);
            }

            var newest = Feed(Item("New", "new", AddonPicture + "4/thumb_620x2000/n.png"), Item("GUN PACK", "gun-pack", AddonPicture + "3/thumb_620x2000/better.gif"));
            KnownAddons.Feed = Serve(
                Feed(Item("Marie&#039;s Wardrobe", "maries-wardrobe", AddonPicture + "2/thumb_620x2000/mw.png", "Change Marie&#39;s\n outfit &amp; more. "), Item("GUN PACK", "gun-pack", AddonPicture + "3/other_size/g.gif"),
                    Item("Elsewhere", "elsewhere", "https://evil.example/downloads/x.gif"), Item("Without", "without", null)),
                Answer("200 OK", System.Text.Encoding.UTF8.GetBytes("<!DOCTYPE html><title>Just a moment...")),
                newest, newest, Answer("503 Service Unavailable"));
            Knowing();
            Is(Picture(null, "GUN PACK") == null, "nothing known yet");
            Load();
            Same(AddonPicture + "2/crop_120x90/mw.png", Picture("maries-wardrobe"));
            Same(AddonPicture + "2/crop_120x90/mw.png", Picture(null, "Marie's Wardrobe"));
            Same(AddonPicture + "3/other_size/g.gif", Picture("gun-pack", "another name"));
            Same("Change Marie's outfit & more.", KnownAddons.Load().Find(null, null, "Marie's Wardrobe").About);
            Is(KnownAddons.Load().Find(null, null, "GUN PACK").About == null, "has no summary");
            Is(Picture("x", "GUN PACK") == null, "the page counts, not the name");
            Is(Picture("elsewhere") == null && Picture("without") == null && Picture(null, "Without") == null && Picture(null, null) == null, "no picture");

            Later(2.9);
            Load();
            Same("1 questions", asked.Count + " questions");                                // three hours have to pass
            Later(0.2);
            Load();
            Is(asked.Count == 2 && Picture("gun-pack") != null, "a web page instead of the feed");
            Load();
            Same("3 questions", asked.Count + " questions");
            Same(AddonPicture + "3/crop_120x90/better.gif", Picture("gun-pack"));
            Is(Picture("new") != null && Picture("maries-wardrobe") != null, "an addon stays known when it's no longer one of the ten newest");
            Later(4);
            Load();
            Load();
            Same("4 questions", asked.Count + " questions");                                // the three hours also count when nothing was new
            Later(4);
            Load();                                                                         // ModDB has a problem
            Load();                                                                         // no internet
            Is(Picture("new") != null, "should have kept them");
            Later(-100);
            KnownAddons.Feed = Serve(newest);
            Load();
            Same("1 questions", asked.Count + " questions");                                // the clock was wrong
            File.WriteAllText(saved, "{\"addons\": [");
            Is(Picture("new") == null, "a damaged file");
        }

        static void Test_Addons_on_a_page()
        {
            const string logo = "https://media.moddb.com/images/games/1/75/74795/PeriScreenLogo.png";
            var addons = Knowing();
            // the list: the last one is what the page itself is about, and a list isn't about an addon
            string list = "[" + string.Join(",", Seen("Dodge Addon", AddonPage + "dodge-addon", AddonPicture + "323/322814/crop_120x90/d.gif"),
                Seen("Old one", AddonPage + "old-one", AddonPicture + "1/1/crop_120x90/o.png"), Seen("Addons - Peripeteia", ModDB.Addons, logo), "{}") + "]";
            Is(addons.LearnPage(list), "news");
            Is(!addons.LearnPage(list) && !addons.LearnPage("[{}]") && !addons.LearnPage("[]") && !addons.LearnPage("null"), "nothing new");
            Is(addons.Picture(ModDB.Addons, null, null) == null, "a game's logo is no mod's picture");
            Same(AddonPicture + "1/1/crop_120x90/o.png", KnownAddons.Load().Picture(null, null, "OldOne"));

            // an addon's own page: the author has changed the picture
            Is(addons.LearnPage("[" + Seen("Dodge Addon - Peripeteia", AddonPage + "dodge-addon", "https://media.moddb.com/images/downloads/1/323/322814/new.gif") + "]"), "a new picture is news");
            foreach (var known in new[] { addons, KnownAddons.Load() })
                foreach (var page in new[] { "dodge-addon", "Dodge-Addon/", "dodge-addon?x=1#downloadsform" })
                    Same(AddonPicture + "323/322814/crop_120x90/new.gif", known.Picture(AddonPage + page, null, null));
            Same(AddonPicture + "323/322814/crop_120x90/new.gif", addons.Picture(null, null, "Dodge"));
            Same(AddonPage + "dodge-addon", addons.Find(null, null, "Dodge").Page);                  // for the button "ModDB page"
            Is(addons.Picture("https://evil.example/games/peripeteia/addons/dodge-addon", null, "Dodge") == null, "another web site");
            Is(addons.LearnPage("[" + Seen("Evade Addon", AddonPage + "dodge-addon", AddonPicture + "323/322814/crop_120x90/new.gif") + "]")
               && addons.Picture(null, null, "Evade") != null && addons.Picture(null, null, "Dodge") == null, "it has another name now");
        }

        static void Test_Summaries()
        {
            const string whole = "Play it in other languages. Click the flag on the main menu, and that's it.", cut = "Play it in other languages. Click the flag...";
            var addons = Knowing();
            bool See(string about, string author = null) => addons.LearnPage("[" + Seen("Languages", AddonPage + "languages", AddonPicture + "1/l.png", about, author) + "]");
            void Knows(string about, string author)
            {
                foreach (var known in new[] { addons, KnownAddons.Load() })
                {
                    Same(about, known.Find(null, null, "Languages").About);
                    Same(author, known.Find(null, null, "Languages").Author);
                }
            }
            Is(See(null), "a new addon");
            Knows(null, null);
            Is(See(cut) && !See(cut), "the beginning is better than nothing");
            Knows(cut, null);
            Is(See("Play it in other languages. Click the flag on the main..."), "a longer beginning");
            Is(See("  " + whole.Replace(" Click", "\\n\\t Click") + "\\n"), "the whole summary");
            Knows(whole, null);
            Is(!See(cut) && !See(whole) && !See(null) && !See(" "), "a page only has the beginning, or nothing");
            Knows(whole, null);

            Is(See(cut, "\\n\\t\\tSomebody ") && !See(cut, "Somebody") && !See(cut), "its own page says who made it");
            Knows(whole, "Somebody");
            Is(See("Now it speaks more..."), "another summary");
            Knows("Now it speaks more...", "Somebody");
            Is(See("Now it speaks more... and more.", "Another"), "another uploader");
            Knows("Now it speaks more... and more.", "Another");
        }

        static void Test_Addon_names()
        {
            foreach (var pair in new[] { "Localization Framework=Peripeteia Localization Framework", "Dodge=Dodge Addon", "SlidingMod=Sliding Addon", "Peripeteia Versus=PERIPETEIA VERSUS",
                "Marie's Wardrobe=Maries Wardrobe", "PT-BR=Peripeteia PT BR Mod", "PeripeteiaCheatMenu=Peripeteia Cheat Menu addon - Peripeteia", "\u65e5\u672c\u8a9e=\u65e5\u672c\u8a9e Mod",
                "Gun!=Gun Animator", "Overhaul!=Gunplay Overhaul", "Model Replacer!=el Replacer", "Peripeteia Mod!=Peripeteia Addon", "!=Peripeteia", "-!=-" })
            {
                bool same = !pair.Contains("!=");
                var names = pair.Split(new[] { same ? "=" : "!=" }, StringSplitOptions.None);
                Is(Knowing(Seen(names[1], AddonPage + "x", AddonPicture + "1/x.png")).Picture(null, null, names[0]) != null == same, pair);
            }
            var addons = Knowing(Seen("Cheat Menu", AddonPage + "a", AddonPicture + "1/a.png"), Seen("Peripeteia Cheat Menu", AddonPage + "b", AddonPicture + "2/b.png"),
                Seen("Night Vision", "https://www.moddb.com/games/another/addons/night-vision", AddonPicture + "3/c.png"));
            Same(AddonPicture + "1/crop_120x90/a.png", addons.Picture(null, null, "cheat menu"));
            Is(addons.Picture(null, null, "CheatMenu") == null, "could be both, so rather none");
            Is(addons.Picture(null, null, "Night Vision") == null, "an addon for another game");
        }

        static void Test_Addon_that_a_mod_came_from()
        {
            string Small(string name) => $"{AddonPicture}{name.Length}/crop_120x90/{name}.png";
            string Page(string name) => Seen(name, AddonPage + name, $"https://media.moddb.com/images/downloads/1/{name.Length}/{name}.png");
            Plugin("Peripeteia/BepInEx/plugins/A/A.dll", "Some.Body.A", "1.0", "Strange name");
            Plugin("Peripeteia/BepInEx/plugins/B/B.dll", "somebody.b", "1.0", "Dodge");
            Plugin("Peripeteia/BepInEx/plugins/C/C.dll", "somebody.c", "1.0", "Helper");
            Mod[] These(string guids) => Mod.In(game).Where(m => guids.Split(' ').Any(m.Has)).ToArray();
            string Shown(KnownAddons known) => string.Join(" ", Mod.In(game).OrderBy(m => m.Main.Guid).Select(m => known.Picture(null, m.Main.Guid, m.Main.Name) is string p ? Path.GetFileNameWithoutExtension(p) : "-"));
            var addons = Knowing(Page("dodge"), Page("first"), Page("pack"), Page("other"));
            Same("- dodge -", Shown(addons));

            addons.Installed(These("somebody.b"), null, false);                     // the player's own file
            addons.Installed(These("somebody.b"), AddonPage + "never-seen", false);
            Same("- dodge -", Shown(addons));
            addons.Installed(These("some.body.a"), AddonPage + "first?x=1", false);
            addons.Installed(These("some.body.a"), null, false);                    // once more, this time by hand
            Same("first dodge -", Shown(addons));
            addons.Installed(These("some.body.a somebody.b somebody.c"), AddonPage + "pack", true);     // only for the one without a picture
            Same("first dodge pack", Shown(addons));
            Same("first dodge pack", Shown(KnownAddons.Load()));                    // after a new start
            addons.Installed(These("somebody.b"), AddonPage + "other", false);      // not the Dodge that everyone knows
            Same("first other pack", Shown(addons));
            addons.Installed(These("somebody.b"), AddonPage + "first", false);      // and then another one
            addons.Installed(These("somebody.b"), AddonPage + "other", false);
            Same("first other pack", Shown(KnownAddons.Load()));

            Same(Small("first"), addons.Picture(null, "SOME.BODY.A", "Strange name"));
            Same(Small("dodge"), addons.Picture(AddonPage + "dodge", "somebody.b", "Dodge"));       // the mod list knows better
            addons.LearnPage("[" + Seen("first", AddonPage + "first", AddonPicture + "5/crop_120x90/new.png") + "]");
            Same("new other pack", Shown(KnownAddons.Load()));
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
        static string Picture(this KnownAddons addons, string page, string guid, string name) => addons.Find(page, guid, name)?.Picture;
    }
}
