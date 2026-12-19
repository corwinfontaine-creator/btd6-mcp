// PROTOTYPE, throwaway. Usage: dotnet run -- <gameDir> <TypeNameSubstring>...
using System.Reflection;
var game = args[0];
var dirs = new[] { Path.Combine(game, "MelonLoader", "Il2CppAssemblies"), Path.Combine(game, "MelonLoader", "net6"), Path.Combine(game, "Mods") };
var paths = dirs.SelectMany(d => Directory.GetFiles(d, "*.dll")).Concat(Directory.GetFiles(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "*.dll")).GroupBy(Path.GetFileName).Select(g => g.First());
using var mlc = new MetadataLoadContext(new PathAssemblyResolver(paths), "System.Private.CoreLib");
var asms = new[] { "Assembly-CSharp.dll", "Btd6ModHelper.dll" }.Select(f => mlc.LoadFromAssemblyPath(paths.First(p => Path.GetFileName(p) == f)));
string T(Type t) { try { return t.IsGenericType ? t.Name.Split('`')[0] + "<" + string.Join(",", t.GetGenericArguments().Select(T)) + ">" : t.Name; } catch { return "?"; } }
foreach (var spec in args.Skip(1)) {
  var parts = spec.Split(':'); // Type[:memberFilter]
  foreach (var a in asms) foreach (var t in SafeTypes(a).Where(t => t.FullName == parts[0] || t.FullName.EndsWith("." + parts[0]))) {
    Console.WriteLine($"== {t.FullName}  ({a.GetName().Name})");
    var flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    foreach (var m in t.GetMethods(flags).Where(m => !m.IsSpecialName && (parts.Length < 2 || m.Name.Contains(parts[1], StringComparison.OrdinalIgnoreCase))).OrderBy(m => m.Name))
      Console.WriteLine($"  {(m.IsStatic ? "static " : "")}{T(m.ReturnType)} {m.Name}({string.Join(", ", m.GetParameters().Select(p => $"{T(p.ParameterType)} {p.Name}"))})");
    foreach (var p in t.GetProperties(flags).Where(p => parts.Length < 2 || p.Name.Contains(parts[1], StringComparison.OrdinalIgnoreCase)).OrderBy(p => p.Name))
      Console.WriteLine($"  prop {T(p.PropertyType)} {p.Name}");
  }
}
static IEnumerable<Type> SafeTypes(Assembly a) { try { return a.GetTypes(); } catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null); } }
