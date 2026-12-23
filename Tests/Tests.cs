using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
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
            if (args.Length == 1 && args[0] == "--pretend-to-be-the-game") { System.Threading.Thread.Sleep(20000); return 0; }
            root = Path.Combine(Path.GetTempPath(), "pmm-tests");
            if (Directory.Exists(root)) FileSwap.DeleteFolder(root);
            Store.Open(Path.Combine(root, "data"));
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

        static void Test_Nothing_changes_while_the_game_runs()
        {
            Plugin("Peripeteia/BepInEx/plugins/A/A.dll", "a", "1.0");
            Plugin("new/BepInEx/plugins/A/A.dll", "a", "1.1");
            Zip("new");
            File.Copy(System.Reflection.Assembly.GetExecutingAssembly().Location, InGame("Peripeteia.exe"), true);
            using (var running = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(InGame("Peripeteia.exe"), "--pretend-to-be-the-game")
                   { UseShellExecute = false, CreateNoWindow = true }))
            {
                System.Threading.Thread.Sleep(300);
                try
                {
                    Fails(() => Install(At("new.zip")), "is running");
                    Fails(() => Mod.In(game).Single().Switch(game, false), "is running");
                    Fails(() => Mod.In(game).Single().Remove(game), "is running");
                    Same("a 1.0 on", Installed());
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
            var data = new byte[3_000_000];
            new Random(2).NextBytes(data);
            long last = 0, size = 0;
            Action<long, long> progress = (d, s) => { last = d; size = s; };

            Web.Download(Serve(data, data.Length), At("ok.bin"), progress, default).Wait();
            Is(File.ReadAllBytes(At("ok.bin")).SequenceEqual(data), "the file is different");
            Same("3000000 of 3000000", $"{last} of {size}");

            Is(Broken(() => Web.Download(Serve(data, data.Length * 2), At("cut.bin"), progress, default).Wait()), "half a file should be a mistake");
            Is(Broken(() => Web.Download(Serve(data, -1), At("404.bin"), progress, default).Wait()), "404 should be a mistake");

            var stop = new System.Threading.CancellationTokenSource(500);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Is(Broken(() => Web.Download(Serve(data, data.Length * 2, 10000), At("silent.bin"), progress, stop.Token).Wait()), "should have stopped");
            Is(clock.ElapsedMilliseconds < 4000, $"Cancel took {clock.ElapsedMilliseconds} ms");
        }

        static bool Broken(Action action)
        {
            try { action(); return false; } catch (AggregateException) { return true; }
        }

        /// <summary>A web server for one answer.</summary>
        /// <param name="size">The size it says the file has, -1 for "not found".</param>
        /// <param name="silence">How long it does nothing after sending the data.</param>
        static string Serve(byte[] data, long size, int silence = 0)
        {
            var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            server.Start();
            System.Threading.Tasks.Task.Run(() =>
            {
                using (var client = server.AcceptTcpClient())
                using (var stream = client.GetStream())
                {
                    stream.Read(new byte[8192], 0, 8192);
                    var head = System.Text.Encoding.ASCII.GetBytes(size < 0 ? "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\n\r\n" : $"HTTP/1.1 200 OK\r\nContent-Length: {size}\r\n\r\n");
                    stream.Write(head, 0, head.Length);
                    if (size >= 0) stream.Write(data, 0, data.Length);
                    System.Threading.Thread.Sleep(silence);
                }
                server.Stop();
            });
            return $"http://127.0.0.1:{((System.Net.IPEndPoint)server.LocalEndpoint).Port}/";
        }

        static void Test_ModDB_addresses()
        {
            Is(ModDB.Owns("https://www.moddb.com/x") && ModDB.Owns("https://fmt3.dl.dbolical.com/dl/x.zip?st=1") && ModDB.Owns("HTTPS://MODDB.COM"), "belongs to ModDB");
            foreach (var other in new[] { "https://moddb.com.evil.example/", "https://evilmoddb.com/", "https://evil.example/moddb.com", "file:///C:/moddb.com", "about:blank", "", null })
                Is(!ModDB.Owns(other) && !ModDB.IsPage(other) && !ModDB.IsWaitingPage(other), $"does not belong to ModDB: {other}");
            Is(ModDB.IsWaitingPage("https://www.moddb.com/addons/start/322756?referer=x"), "waiting page");
            Is(!ModDB.IsWaitingPage(ModDB.Addons + "/x?a=/start/") && !ModDB.IsPage("http://www.moddb.com/"), "no waiting page, no safe page");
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
                + "{\"name\":\"elsewhere\",\"guid\":\"c\",\"version\":\"1.0\",\"page\":\"https://moddb.com.evil.example/x\"}]}");
            Same("A", string.Join(",", list.Mods.Select(m => m.Name)));
            Plugin("Peripeteia/BepInEx/plugins/A/A.dll", "A.B", "1.0");
            Same("A", list.Find(Mod.In(game).Single()).Name);
            foreach (var broken in new[] { "", "{", "[]", "{\"mods\":3}", "{\"updated\":\"x\"}", "404: Not Found" })
            {
                bool threw = false;
                try { ModList.Parse(broken); } catch (Exception e) when (!(e is NullReferenceException)) { threw = true; }
                Is(threw, $"should not be taken as a list: {broken}");
            }
        }

        static void Test_The_real_mod_list()
        {
            var file = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (file != null && !File.Exists(Path.Combine(file.FullName, "modlist.json"))) file = file.Parent;
            Is(file != null, "modlist.json not found");
            var text = File.ReadAllText(Path.Combine(file.FullName, "modlist.json"));
            var list = ModList.Parse(text);
            Same(text.Split(new[] { "\"guid\"" }, StringSplitOptions.None).Length - 1 + " mods", list.Mods.Count + " mods");
            Is(list.Mods.Select(m => m.Guid.ToLowerInvariant()).Distinct().Count() == list.Mods.Count, "a guid is in the list twice");
            Is(list.Mods.Select(m => m.Page).Distinct().Count() == list.Mods.Count, "a page is in the list twice");
            foreach (var mod in list.Mods)
                Is(!string.IsNullOrEmpty(mod.About) && !string.IsNullOrEmpty(mod.Author) && !string.IsNullOrEmpty(mod.WorksWith), $"{mod.Name} lacks something");
        }

        static T Also<T>(this T value, Action<T> action) { action(value); return value; }
    }
}
