using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Text.Json;
using System.Windows.Threading;
using DeskBar.Items;

namespace DeskBar.Core;

/// <summary>A kind of item that can be added to the bar.</summary>
/// <param name="Source">"Built in", or the plugin's file name.</param>
/// <param name="Create">Makes a new copy; called once for each display.</param>
public sealed record ItemType(string Id, string Name, string Description, string Glyph, BarZone Zone, string Source, Func<BarItem> Create)
{
    public bool BuiltIn => Source == "Built in";
}

/// <summary>One file in a plugins folder, for the Plugins page. Status is the names found or the error.</summary>
public sealed record PluginFile(string Name, string Path, string Status, bool Ok);

/// <summary>Finds items: built in, in plugin DLLs, and in JSON command files. Watches the folder for changes.</summary>
public sealed class PluginManager : IDisposable
{
    public static string UserFolder { get; } = Path.Combine(ConfigStore.Folder, "Plugins");
    // Plugins delivered with DeskBar itself, next to the program.
    static string AppFolder { get; } = Path.Combine(AppContext.BaseDirectory, "Plugins");

    // One folder that cannot be opened must not keep DeskBar from starting.
    static readonly EnumerationOptions Everywhere = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };

    // DLLs already loaded. They can never be unloaded, so the same version must not be loaded twice.
    readonly Dictionary<string, (DateTime Time, long Size, List<ItemType> Types)> _dlls = new(StringComparer.OrdinalIgnoreCase);
    // Copying a plugin causes a burst of file events; load once it is quiet.
    readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(700) };
    readonly FileSystemWatcher _watcher;
    readonly List<ItemType> _builtIn;
    // Attempts at a file that is still being copied.
    int _retries;

    /// <summary>All kinds of items by id. Replaced as a whole by each load.</summary>
    public Dictionary<string, ItemType> Types { get; private set; } = [];
    public List<PluginFile> Files { get; private set; } = [];
    /// <summary>The plugins were loaded again.</summary>
    public event Action? Changed;

    public PluginManager()
    {
        Directory.CreateDirectory(UserFolder);
        _builtIn = Scan(typeof(PluginManager).Assembly, "Built in");
        Load();
        _debounce.Tick += (_, _) => { _debounce.Stop(); Reload(); };
        _watcher = new FileSystemWatcher(UserFolder) { IncludeSubdirectories = true };
        // The watcher calls from its own thread; everything else here belongs to the UI thread.
        var ui = Dispatcher.CurrentDispatcher;
        void Poke(object s, FileSystemEventArgs e) => ui.BeginInvoke(() => { _retries = 0; Schedule(); });
        _watcher.Changed += Poke;
        _watcher.Created += Poke;
        _watcher.Deleted += Poke;
        _watcher.Renamed += (s, e) => Poke(s, e);
        _watcher.EnableRaisingEvents = true;
    }

    void Schedule() { _debounce.Stop(); _debounce.Start(); }

    /// <summary>Reads the plugin folders again.</summary>
    public void Reload()
    {
        Load();
        Changed?.Invoke();
    }

    /// <summary>Finds all items. A plugin that fails is listed with its error and does not stop the others.</summary>
    void Load()
    {
        var types = _builtIn.ToDictionary(t => t.Id);
        var files = new List<PluginFile>();
        var busy = false;

        // Reads one file and records how that went. The first item to claim an id keeps it.
        void Take(string path, Func<List<ItemType>?> read)
        {
            var name = Path.GetFileName(path);
            try
            {
                if (read() is not { } found) return;
                var taken = found.Where(t => types.ContainsKey(t.Id)).Select(t => t.Id).ToList();
                foreach (var t in found) types.TryAdd(t.Id, t);
                files.Add(taken.Count > 0
                    ? new(name, path, $"Id already in use: {string.Join(", ", taken)}", false)
                    : new(name, path, found.Count == 0 ? "No items found" : string.Join(", ", found.Select(t => t.Name)), found.Count > 0));
            }
            catch (Exception e)
            {
                busy |= e is IOException; // most likely still being copied
                Log.Write($"Plugin {path} failed to load", e);
                files.Add(new(name, path, e is ReflectionTypeLoadException r ? r.LoaderExceptions[0]?.Message ?? e.Message : e.Message, false));
            }
        }

        foreach (var folder in new[] { UserFolder, AppFolder }.Where(Directory.Exists))
        {
            foreach (var dll in Directory.EnumerateFiles(folder, "*.dll", Everywhere)) Take(dll, () => ReadDll(dll));
            foreach (var json in Directory.EnumerateFiles(folder, "*.bar.json", Everywhere)) Take(json, () => [ReadJson(json)]);
        }
        Types = types;
        Files = files;
        if (busy && _retries++ < 5) Schedule();
    }

    /// <summary>Null when the DLL is not a plugin, for example a plugin's own dependency.</summary>
    List<ItemType>? ReadDll(string path)
    {
        var info = new FileInfo(path);
        if (_dlls.TryGetValue(path, out var c) && c.Time == info.LastWriteTimeUtc && c.Size == info.Length) return c.Types;

        var bytes = File.ReadAllBytes(path); // from memory, so the file stays free to be replaced or deleted
        if (!ReferencesSdk(bytes)) return null;
        var context = new PluginContext(path);
        var asm = context.LoadFromStream(new MemoryStream(bytes));
        var types = Scan(asm, info.Name);
        _dlls[path] = (info.LastWriteTimeUtc, info.Length, types);
        return types;
    }

    /// <summary>Looks in the DLL without running any of it.</summary>
    static bool ReferencesSdk(byte[] bytes)
    {
        try
        {
            using var pe = new PEReader(new MemoryStream(bytes));
            if (!pe.HasMetadata) return false;
            var md = pe.GetMetadataReader();
            return md.AssemblyReferences.Any(r => md.GetString(md.GetAssemblyReference(r).Name) == "DeskBar.Sdk");
        }
        catch (BadImageFormatException) { return false; }
    }

    /// <summary>Finds the classes that derive from <see cref="BarItem"/> and have a <see cref="BarItemAttribute"/>.</summary>
    static List<ItemType> Scan(Assembly asm, string source) =>
        (from t in asm.GetTypes()
         where !t.IsAbstract && t.IsSubclassOf(typeof(BarItem))
         let a = t.GetCustomAttribute<BarItemAttribute>()
         where a is not null
         select new ItemType(a.Id, a.Name, a.Description, a.Glyph, a.Zone, source, () => (BarItem)Activator.CreateInstance(t)!)).ToList();

    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    /// <summary>Reads a *.bar.json file. The id comes from the file name, so renaming the file makes it a new item.</summary>
    static ItemType ReadJson(string path)
    {
        var d = JsonSerializer.Deserialize<CommandDefinition>(File.ReadAllText(path), JsonOptions)
                ?? throw new JsonException("The file is empty");
        if (string.IsNullOrWhiteSpace(d.Name)) throw new JsonException("\"name\" is missing");
        if (string.IsNullOrWhiteSpace(d.Command) && string.IsNullOrWhiteSpace(d.TextCommand))
            throw new JsonException("Add \"command\" or \"textCommand\"");
        var id = "command:" + Path.GetFileName(path)[..^".bar.json".Length].ToLowerInvariant();
        return new(id, d.Name, d.Tooltip ?? "Custom command", d.Glyph ?? "\uE756", d.Zone, Path.GetFileName(path), () => new CommandItem(d));
    }

    public void Dispose() => _watcher.Dispose();

    /// <summary>
    /// One context per loaded version. Not collectible: WPF keeps references to types it has seen, so
    /// unloading would never complete.
    /// </summary>
    sealed class PluginContext(string path) : AssemblyLoadContext(Path.GetFileName(path))
    {
        readonly AssemblyDependencyResolver _resolver = new(path);

        // The SDK must be DeskBar's own copy: types from a second copy would not count as the same BarItem.
        // Everything else comes from the plugin's folder if it is there, or else from DeskBar.
        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name == "DeskBar.Sdk") return typeof(BarItem).Assembly;
            var p = _resolver.ResolveAssemblyToPath(name) ?? Path.Combine(Path.GetDirectoryName(path)!, name.Name + ".dll");
            return File.Exists(p) ? LoadFromStream(new MemoryStream(File.ReadAllBytes(p))) : null;
        }

        protected override IntPtr LoadUnmanagedDll(string name) =>
            _resolver.ResolveUnmanagedDllToPath(name) is { } p ? LoadUnmanagedDllFromPath(p) : 0;
    }
}
