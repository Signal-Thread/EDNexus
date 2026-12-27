#:property PublishAot=false
#:property TreatWarningsAsErrors=true

// Builds a library's GitHub wiki: the guides in docs/wiki, plus an API reference written from the assembly and its
// XML docs (one page per namespace, API-<last part>.md, and an index, API-reference.md). Then checks every link
// between the pages. .github/workflows/wiki.yml publishes the result; docs/libraries.md says how to run it locally.
//
//   dotnet run tools/BuildWiki.cs -- <library.dll> <guides folder> <output folder> <wiki url>
//
// The .xml must be beside the .dll, and so must its dependencies (dotnet publish puts them there). Only public
// types in or under the namespace named like the assembly are written. EDNexus and OrbitOS have the same copy of this file.

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

if (args.Length != 4)
{
    Console.Error.WriteLine("usage: dotnet run tools/BuildWiki.cs -- <library.dll> <guides folder> <output folder> <wiki url>");
    return 2;
}

var dll = Path.GetFullPath(args[0]);
var outDir = Directory.CreateDirectory(args[2]).FullName;
var wikiUrl = args[3].TrimEnd('/');
var root = Path.GetFileNameWithoutExtension(dll);

foreach (var old in Directory.EnumerateFiles(outDir, "*.md")) File.Delete(old);

// Guides link to each other as files (Journal.md), so they also work in the repository. The wiki has no .md.
foreach (var guide in Directory.EnumerateFiles(args[1], "*.md"))
    File.WriteAllText(Path.Combine(outDir, Path.GetFileName(guide)),
        Regex.Replace(File.ReadAllText(guide), @"\]\((?!\w+:)([\w-]+)\.md(#[\w-]+)?\)", $"]({wikiUrl}/$1$2)"));

AssemblyLoadContext.Default.Resolving += (context, name) =>
    Path.Combine(Path.GetDirectoryName(dll)!, name.Name + ".dll") is var path && File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(dll);

var types = assembly.GetExportedTypes()
    .Where(t => t.Namespace == root || t.Namespace?.StartsWith(root + ".", StringComparison.Ordinal) == true)
    .OrderBy(Names.Of, StringComparer.Ordinal).ToList();
if (types.Count == 0)
{
    Console.Error.WriteLine($"No public types in {root}");
    return 1;
}

var pages = new Pages(XDocument.Load(Path.ChangeExtension(dll, ".xml")), types);
var index = new StringBuilder($"Every public type in `{root}`, generated from the code on `main`. The sidebar links the guides.\n");
foreach (var ns in types.GroupBy(t => t.Namespace!).OrderBy(g => g.Key, StringComparer.Ordinal))
{
    File.WriteAllText(Path.Combine(outDir, Names.Page(ns.Key) + ".md"), pages.Namespace(ns.Key, ns));
    index.Append($"\n## {ns.Key}\n\n| Type | |\n|---|---|\n");
    foreach (var type in ns) index.Append($"| {pages.Link(type)} | {pages.Summary(type)} |\n");
}
File.WriteAllText(Path.Combine(outDir, "API-reference.md"), index.ToString());

var problems = pages.Undocumented.Distinct().Select(id => $"no summary: {id}").Concat(Links.Broken(outDir, wikiUrl)).ToList();
foreach (var problem in problems) Console.Error.WriteLine(problem);
Console.WriteLine($"{types.Count} types and {Directory.GetFiles(outDir, "*.md").Length} pages written to {outDir}");
return problems.Count == 0 ? 0 : 1;

/// <summary>Checks the links between the pages.</summary>
static class Links
{
    public static IEnumerable<string> Broken(string folder, string wikiUrl)
    {
        var pages = Directory.EnumerateFiles(folder, "*.md").ToDictionary(f => Path.GetFileNameWithoutExtension(f), File.ReadAllText);
        var anchors = pages.ToDictionary(p => p.Key, p => Prose(p.Value).Split('\n').Where(l => l.StartsWith('#')).Select(l => Anchor(l.TrimStart('#').Trim())).ToHashSet());
        foreach (var (name, text) in pages)
            foreach (var target in Regex.Matches(Prose(text), @"\]\(([^)\s]+)\)").Select(m => m.Groups[1].Value).Distinct())
            {
                var link = target.StartsWith(wikiUrl + "/", StringComparison.Ordinal) ? target[(wikiUrl.Length + 1)..] : target;
                if (link == wikiUrl || link.Contains(':')) continue;     // the wiki's front page, or another site
                var parts = link.Split('#', 2);
                var page = parts[0].Length == 0 ? name : parts[0];
                if (!anchors.TryGetValue(page, out var known) || (parts.Length == 2 && !known.Contains(parts[1])))
                    yield return $"broken link in {name}: {target}";
            }
    }

    /// <summary>The id GitHub gives a heading.</summary>
    public static string Anchor(string heading)
        => Regex.Replace(System.Net.WebUtility.HtmlDecode(heading).ToLowerInvariant(), @"[^\w\- ]", "").Replace(' ', '-');

    private static string Prose(string text) => Regex.Replace(text, @"^```.*?^```", "", RegexOptions.Multiline | RegexOptions.Singleline);
}

/// <summary>How types are written in C#, in links and in XML documentation ids.</summary>
static class Names
{
    private static readonly Dictionary<Type, string> Keywords = new()
    {
        [typeof(void)] = "void", [typeof(object)] = "object", [typeof(string)] = "string", [typeof(bool)] = "bool", [typeof(char)] = "char",
        [typeof(byte)] = "byte", [typeof(sbyte)] = "sbyte", [typeof(short)] = "short", [typeof(ushort)] = "ushort", [typeof(int)] = "int",
        [typeof(uint)] = "uint", [typeof(long)] = "long", [typeof(ulong)] = "ulong", [typeof(float)] = "float", [typeof(double)] = "double",
        [typeof(decimal)] = "decimal",
    };

    public static string Page(string ns) => "API-" + ns[(ns.LastIndexOf('.') + 1)..];

    /// <summary>The name of a declared type, with its outer type and type parameters.</summary>
    public static string Of(Type t)
    {
        var name = t.Name.Split('`')[0];
        if (t.IsGenericTypeDefinition) name += $"<{string.Join(", ", t.GetGenericArguments().Select(a => a.Name))}>";
        return t.DeclaringType is { } outer ? $"{Of(outer)}.{name}" : name;
    }

    /// <summary>A type as used in a signature. <paramref name="tuples"/> holds the tuple element names, outermost first.</summary>
    public static string Use(Type t, NullabilityInfo? n, Queue<string?> tuples)
    {
        if (t.IsByRef) return Use(t.GetElementType()!, n?.ElementType ?? n, tuples);
        if (Nullable.GetUnderlyingType(t) is { } value) return Use(value, null, tuples) + "?";
        var suffix = n is { ReadState: NullabilityState.Nullable } or { WriteState: NullabilityState.Nullable } && !t.IsValueType ? "?" : "";
        if (Keywords.TryGetValue(t, out var keyword)) return keyword + suffix;
        if (t.IsArray) return Use(t.GetElementType()!, n?.ElementType, tuples) + "[]" + suffix;
        if (!t.IsGenericType) return t.Name + suffix;

        var arguments = t.GetGenericArguments();
        var infos = n?.GenericTypeArguments is { } g && g.Length == arguments.Length ? g : null;
        if (t.IsAssignableTo(typeof(ITuple)) && t.IsValueType)
        {
            var names = arguments.Select(_ => tuples.TryDequeue(out var name) ? name : null).ToArray();
            return $"({string.Join(", ", arguments.Select((a, i) => $"{Use(a, infos?[i], tuples)} {names[i]}".TrimEnd()))})";
        }
        return $"{t.Name.Split('`')[0]}<{string.Join(", ", arguments.Select((a, i) => Use(a, infos?[i], tuples)))}>{suffix}";
    }

    public static Queue<string?> Tuples(ICustomAttributeProvider member)
        => new(member.GetCustomAttributes(typeof(TupleElementNamesAttribute), false).OfType<TupleElementNamesAttribute>()
            .FirstOrDefault()?.TransformNames ?? []);

    /// <summary>The compiler's documentation id, such as <c>M:Ns.Type.Method(System.String)</c>.</summary>
    public static string Id(MemberInfo m) => m switch
    {
        Type t => "T:" + IdType(t),
        MethodBase b => $"M:{IdType(b.DeclaringType!)}.{(b.IsConstructor ? "#ctor" : b.Name)}{(b.IsGenericMethod ? "``" + b.GetGenericArguments().Length : "")}{IdParameters(b.GetParameters())}",
        PropertyInfo p => $"P:{IdType(p.DeclaringType!)}.{p.Name}{IdParameters(p.GetIndexParameters())}",
        FieldInfo f => $"F:{IdType(f.DeclaringType!)}.{f.Name}",
        EventInfo e => $"E:{IdType(e.DeclaringType!)}.{e.Name}",
        _ => throw new ArgumentException(m.ToString()),
    };

    private static string IdParameters(ParameterInfo[] ps) => ps.Length == 0 ? "" : $"({string.Join(",", ps.Select(p => IdType(p.ParameterType)))})";

    private static string IdType(Type t)
    {
        if (t.IsByRef) return IdType(t.GetElementType()!) + "@";
        if (t.IsArray) return IdType(t.GetElementType()!) + "[]";
        if (t.IsGenericParameter) return (t.DeclaringMethod is null ? "`" : "``") + t.GenericParameterPosition;
        var name = (t.DeclaringType is { } outer ? IdType(outer) : t.Namespace) + "." + t.Name;
        return t.IsGenericType && !t.IsGenericTypeDefinition
            ? $"{name.Split('`')[0]}{{{string.Join(",", t.GetGenericArguments().Select(IdType))}}}"
            : name;
    }
}

/// <summary>Turns types and their XML documentation into Markdown.</summary>
sealed class Pages
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private readonly Dictionary<string, XElement> _docs;
    private readonly Dictionary<string, Type> _types;
    private readonly NullabilityInfoContext _nullability = new();

    public Pages(XDocument docs, IEnumerable<Type> types)
    {
        _docs = docs.Descendants("member").ToDictionary(m => (string)m.Attribute("name")!);
        _types = types.ToDictionary(t => Names.Id(t)[2..]);
    }

    /// <summary>Ids of the members written without a summary.</summary>
    public List<string> Undocumented { get; } = [];

    public string Link(Type t) => $"[`{Names.Of(t)}`]({Names.Page(t.Namespace!)}#{Links.Anchor(Names.Of(t))})";

    public string Summary(MemberInfo m)
    {
        var text = Inline(Doc(m)?.Element("summary"));
        if (text.Length == 0) Undocumented.Add(Names.Id(m));
        return text;
    }

    public string Namespace(string ns, IEnumerable<Type> types)
    {
        var page = new StringBuilder($"`using {ns};`\n");
        foreach (var t in types)
        {
            page.Append($"\n## {Names.Of(t).Replace("<", "&lt;").Replace(">", "&gt;")}\n\n{Block(Doc(t)?.Element("summary"))}\n\n```csharp\n{Declaration(t)}\n```\n");
            if (Doc(t)?.Element("remarks") is { } remarks) page.Append($"\n{Block(remarks)}\n");
            foreach (var parameter in t.GetGenericArguments())
                if (Doc(t)?.Elements("typeparam").FirstOrDefault(e => (string?)e.Attribute("name") == parameter.Name) is { } typeParameter)
                    page.Append($"\n`{parameter.Name}`: {Inline(typeParameter)}\n");

            if (t.IsEnum)
            {
                page.Append("\n| Value | |\n|---|---|\n");
                foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Static))
                    page.Append($"| `{f.Name}` = {Convert.ToInt64(f.GetRawConstantValue())} | {Summary(f)} |\n");
                continue;
            }
            Table(page, "Constructors", t.GetConstructors().Where(c => c.GetParameters().Length > 0 || Doc(c) is not null));
            Table(page, "Constants and fields", t.GetFields(Declared));
            Table(page, "Properties", t.GetProperties(Declared));
            Table(page, "Methods", t.GetMethods(Declared).Where(m => !m.IsSpecialName && !Generated(m) && Doc(m)?.Element("inheritdoc") is null));
            Table(page, "Events", t.GetEvents(Declared));
        }
        return page.ToString();
    }

    private void Table(StringBuilder page, string title, IEnumerable<MemberInfo> members)
    {
        var rows = members.OrderBy(m => m.MetadataToken).ToList();
        if (rows.Count == 0) return;
        page.Append($"\n**{title}**\n\n| | |\n|---|---|\n");
        foreach (var m in rows)
        {
            // A record's constructor repeats what the type and its properties say.
            if (m is ConstructorInfo && Doc(m) is { } own && Doc(m.DeclaringType!) is { } type && own.Element("summary")?.Value == type.Element("summary")?.Value)
            {
                page.Append($"| `{Signature(m).Replace("|", "\\|")}` | |\n");
                continue;
            }
            var cell = new StringBuilder(m is ConstructorInfo && Doc(m)?.Element("summary") is null ? "" : Summary(m));
            var parameters = Doc(m)?.Elements("param").Where(p => Inline(p).Length > 0).ToList() ?? [];
            foreach (var p in parameters) cell.Append($"<br>`{(string?)p.Attribute("name")}`: {Inline(p)}");
            if (Doc(m)?.Element("returns") is { } returns) cell.Append($"<br>Returns: {Inline(returns)}");
            foreach (var e in Doc(m)?.Elements("exception") ?? []) cell.Append($"<br>Throws {Reference(e)}: {Inline(e)}");
            if (Doc(m)?.Element("remarks") is { } remarks) cell.Append($"<br>{Inline(remarks)}");
            var text = cell.ToString();
            page.Append($"| `{Signature(m).Replace("|", "\\|")}` | {(text.StartsWith("<br>") ? text[4..] : text)} |\n");
        }
    }

    private static bool Generated(MemberInfo m) => m.IsDefined(typeof(CompilerGeneratedAttribute), false);

    private XElement? Doc(MemberInfo m) => _docs.GetValueOrDefault(Names.Id(m));

    private static string Declaration(Type t)
    {
        var record = t.GetMethod("<Clone>$") is not null || (t.IsValueType && !t.IsEnum && t.GetMethod("PrintMembers", BindingFlags.NonPublic | BindingFlags.Instance) is not null);
        var kind = t switch
        {
            { IsInterface: true } => "interface",
            { IsEnum: true } => "enum",
            { IsValueType: true } => (t.IsDefined(typeof(IsReadOnlyAttribute)) ? "readonly " : "") + (record ? "record struct" : "struct"),
            _ => (t.IsAbstract && t.IsSealed ? "static " : t.IsAbstract ? "abstract " : t.IsSealed ? "sealed " : "") + (record ? "record" : "class"),
        };
        var bases = new List<Type>();
        if (t is { IsClass: true, BaseType: { } b } && b != typeof(object)) bases.Add(b);
        if (!t.IsEnum)
            bases.AddRange(t.GetInterfaces().Except(t.BaseType?.GetInterfaces() ?? []).Where(i => !(i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEquatable<>))));
        return $"public {kind} {Names.Of(t)}{(bases.Count == 0 ? "" : " : " + string.Join(", ", bases.Select(i => Names.Use(i, null, []))))}";
    }

    private string Signature(MemberInfo m)
    {
        switch (m)
        {
            case ConstructorInfo c:
                return $"{c.DeclaringType!.Name.Split('`')[0]}({Parameters(c)})";
            case MethodInfo method:
                var generic = method.IsGenericMethod ? $"<{string.Join(", ", method.GetGenericArguments().Select(a => a.Name))}>" : "";
                return $"{Static(method)}{Names.Use(method.ReturnType, _nullability.Create(method.ReturnParameter), Names.Tuples(method.ReturnParameter))} {method.Name}{generic}({Parameters(method)})";
            case PropertyInfo p:
                var set = p.SetMethod is not { IsPublic: true } s ? ""
                    : s.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)) ? " init;" : " set;";
                return $"{Static(p.GetMethod!)}{(p.IsDefined(typeof(RequiredMemberAttribute)) ? "required " : "")}{Names.Use(p.PropertyType, _nullability.Create(p), Names.Tuples(p))} {p.Name} {{ get;{set} }}";
            case FieldInfo f:
                var type = Names.Use(f.FieldType, _nullability.Create(f), Names.Tuples(f));
                return f.IsLiteral ? $"const {type} {f.Name} = {Literal(f.GetRawConstantValue())}" : $"{(f.IsStatic ? "static " : "")}{(f.IsInitOnly ? "readonly " : "")}{type} {f.Name}";
            case EventInfo e:
                return $"event {Names.Use(e.EventHandlerType!, _nullability.Create(e), Names.Tuples(e)).TrimEnd('?')} {e.Name}";
            default:
                throw new ArgumentException(m.ToString());
        }
    }

    private static string Static(MethodInfo m) => m.IsStatic ? "static " : "";

    private string Parameters(MethodBase m) => string.Join(", ", m.GetParameters().Select(p =>
        (p.IsOut ? "out " : p.ParameterType.IsByRef ? (p.IsIn ? "in " : "ref ") : p.IsDefined(typeof(ParamArrayAttribute)) ? "params " : "")
        + $"{Names.Use(p.ParameterType, _nullability.Create(p), Names.Tuples(p))} {p.Name}"
        + (p.HasDefaultValue ? $" = {(p.DefaultValue is null && p.ParameterType.IsValueType && Nullable.GetUnderlyingType(p.ParameterType) is null ? "default" : Literal(p.DefaultValue))}" : "")));

    private static string Literal(object? value) => value switch
    {
        null => "null",
        string s => $"\"{s}\"",
        bool b => b ? "true" : "false",
        Enum e => $"{e.GetType().Name}.{e}",
        _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!,
    };

    /// <summary>Documentation as one line, for a table cell.</summary>
    private string Inline(XElement? e) => Regex.Replace(Block(e), @"\s*\n\s*", "<br>").Replace("|", "\\|");

    /// <summary>Documentation as paragraphs, each on one line.</summary>
    private string Block(XElement? e)
    {
        if (e is null) return "";
        var text = new StringBuilder();
        foreach (var node in e.Nodes())
            text.Append(node switch
            {
                XText t => Regex.Replace(t.Value, @"\s+", " ").Replace("<", "&lt;").Replace(">", "&gt;").Replace("*", "\\*").Replace("_", "\\_"),
                XElement { Name.LocalName: "c" or "code" } c => $"`{Regex.Replace(c.Value.Trim(), @"\s+", " ")}`",
                XElement { Name.LocalName: "see" or "seealso" } s => Reference(s),
                XElement { Name.LocalName: "paramref" or "typeparamref" } p => $"`{(string?)p.Attribute("name")}`",
                XElement { Name.LocalName: "para" } p => $"\n\n{Block(p)}\n\n",
                XElement { Name.LocalName: "list" } l => "\n\n" + string.Join("\n", l.Elements("item").Select(i => "- " + Inline(i))) + "\n\n",
                XElement x => Block(x),
                _ => "",
            });
        return Regex.Replace(string.Join("\n", text.ToString().Split('\n').Select(l => l.Trim())), @"\n{3,}", "\n\n").Trim();
    }

    /// <summary>A <c>cref</c> as a link when the type is in this reference, else as code.</summary>
    private string Reference(XElement e)
    {
        if ((string?)e.Attribute("href") is { } href) return $"[{(e.Value.Length > 0 ? e.Value : href)}]({href})";
        if ((string?)e.Attribute("langword") is { } word) return $"`{word}`";
        if ((string?)e.Attribute("cref") is not { } cref) return e.Value;

        var id = cref[2..].Split('(')[0];
        if (_types.TryGetValue(id, out var type)) return Link(type);
        var dot = id.LastIndexOf('.');
        var member = Regex.Replace(id[(dot + 1)..], "`+[0-9]+", "");
        // The outer type is named in the text, and the link goes to its section.
        return dot > 0 && !cref.StartsWith("T:") && _types.TryGetValue(id[..dot], out var owner)
            ? Link(owner).Replace("`]", $".{member}`]")
            : $"`{member}`";
    }
}
