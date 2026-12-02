// Reads the project's C# code with the compiler's own parser and writes codemap.json for the site.
// Usage: dotnet run --project Tools/CodeMap -- <sourceDir> <outputJson> [previousSourceDir]
// With a previous copy of the code, classes and members that did not exist there are marked isNew.
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

var sourceDir = Path.GetFullPath(args.Length > 0 ? args[0] : "Assets/Scripts");
var outputPath = Path.GetFullPath(args.Length > 1 ? args[1] : "codemap.json");
var previousDir = args.Length > 2 && Directory.Exists(args[2]) ? Path.GetFullPath(args[2]) : null;

var parseOptions = new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.Parse,
    preprocessorSymbols: new[] { "UNITY_EDITOR" });
var trees = Directory.GetFiles(sourceDir, "*.cs", SearchOption.AllDirectories)
    .OrderBy(f => f, StringComparer.Ordinal)
    .Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), parseOptions, f))
    .ToList();

// CI has no Unity, so a tiny stand-in gives AddComponent<T>()/GetComponent<T>() a return type;
// without it `var b = go.AddComponent<X>(); b.Init()` loses the Init call.
var unityStub = CSharpSyntaxTree.ParseText("""
    namespace UnityEngine {
        public class Object {
            public static T Instantiate<T>(T original, params object[] rest) where T : Object => default;
            public static T FindFirstObjectByType<T>(params object[] rest) where T : Object => default;
            public static T FindAnyObjectByType<T>(params object[] rest) where T : Object => default;
            public static T FindObjectOfType<T>(params object[] rest) where T : Object => default;
            public static T[] FindObjectsByType<T>(params object[] rest) where T : Object => default;
        }
        public class GameObject : Object {
            public GameObject(params object[] rest) { }
            public T AddComponent<T>() where T : Component => default;
            public T GetComponent<T>() => default;
            public bool TryGetComponent<T>(out T component) { component = default; return false; }
            public T GetComponentInChildren<T>(params object[] rest) => default;
            public T GetComponentInParent<T>(params object[] rest) => default;
            public T[] GetComponentsInChildren<T>(params object[] rest) => default;
        }
        public class Component : Object {
            public GameObject gameObject;
            public T GetComponent<T>() => default;
            public bool TryGetComponent<T>(out T component) { component = default; return false; }
            public T GetComponentInChildren<T>(params object[] rest) => default;
            public T GetComponentInParent<T>(params object[] rest) => default;
            public T[] GetComponentsInChildren<T>(params object[] rest) => default;
        }
        public class Behaviour : Component { }
        public class MonoBehaviour : Behaviour { }
        public class ScriptableObject : Object {
            public static T CreateInstance<T>() where T : ScriptableObject => default;
        }
    }
    """, parseOptions, "UnityStub.cs");

var compilation = CSharpCompilation.Create("CodeMap", trees.Append(unityStub),
    new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

var unityCallbacks = new HashSet<string> {
    "Awake", "Start", "Update", "FixedUpdate", "LateUpdate", "OnEnable", "OnDisable", "OnDestroy",
    "OnDrawGizmos", "OnDrawGizmosSelected", "OnValidate", "OnGUI", "OnApplicationQuit", "Reset" };

var (oldTypes, oldMembers) = previousDir != null ? SyntaxKeys(previousDir, parseOptions) : (null, null);
var types = new List<object>();
var edges = new Dictionary<(string from, string to, string kind), int>();

foreach (var tree in trees)
{
    var model = compilation.GetSemanticModel(tree);
    var file = Path.GetRelativePath(sourceDir, tree.FilePath).Replace('\\', '/');
    var group = Path.GetDirectoryName(file)!.Replace('\\', '/');

    foreach (var decl in tree.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
    {
        var type = model.GetDeclaredSymbol(decl);
        if (type == null) continue;
        var typeId = Id(type);

        var baseTypes = new List<string>();
        if (type.BaseType != null && IsOurs(type.BaseType))
        {
            baseTypes.Add(Id(type.BaseType));
            Edge(typeId, Id(type.BaseType), "inherits");
        }
        foreach (var i in type.Interfaces.Where(IsOurs))
        {
            baseTypes.Add(Id(i));
            Edge(typeId, Id(i), "inherits");
        }

        var members = new List<object>();
        var hasNewMembers = false;
        IEnumerable<MemberDeclarationSyntax> memberDecls = decl switch
        {
            TypeDeclarationSyntax t => t.Members.Where(m => m is not BaseTypeDeclarationSyntax),
            EnumDeclarationSyntax e => e.Members,
            _ => Enumerable.Empty<MemberDeclarationSyntax>()
        };

        foreach (var m in memberDecls)
        {
            var refs = new SortedSet<string>();
            foreach (var node in m.DescendantNodes())
                Collect(node, model, typeId, refs);
            var calls = Calls(m, model);
            var span = m.GetLocation().GetLineSpan();

            foreach (var symbol in DeclaredSymbols(m, model))
            {
                var kind = Kind(symbol);
                if (kind == null) continue;
                var valueType = symbol switch
                {
                    IFieldSymbol f => f.Type,
                    IPropertySymbol p => p.Type,
                    _ => null
                };
                if (valueType != null)
                    foreach (var used in TypeAndArgs(valueType).Where(IsOurs))
                        if (Id(used) != typeId) Edge(typeId, Id(used), "uses");

                var memberName = symbol is IMethodSymbol { MethodKind: MethodKind.Constructor } ? type.Name : symbol.Name;
                var memberIsNew = oldMembers != null && oldTypes.Contains(typeId)
                    && !oldMembers.Contains(MemberKey(typeId, memberName, symbol is IMethodSymbol pm ? pm.Parameters.Length : -1));
                hasNewMembers |= memberIsNew;
                members.Add(new
                {
                    name = memberName,
                    kind,
                    signature = Signature(symbol),
                    access = symbol.DeclaredAccessibility.ToString().ToLowerInvariant(),
                    isStatic = symbol.IsStatic,
                    isAbstract = symbol.IsAbstract,
                    isOverride = symbol.IsOverride,
                    unityCallback = symbol is IMethodSymbol && unityCallbacks.Contains(symbol.Name),
                    line = span.StartLinePosition.Line + 1,
                    lines = span.EndLinePosition.Line - span.StartLinePosition.Line + 1,
                    summary = Summary(symbol),
                    refs = refs.ToList(),
                    calls,
                    isNew = memberIsNew,
                });
            }
        }

        types.Add(new
        {
            id = typeId,
            name = type.Name,
            kind = decl switch
            {
                EnumDeclarationSyntax => "enum",
                InterfaceDeclarationSyntax => "interface",
                StructDeclarationSyntax => "struct",
                RecordDeclarationSyntax => "record",
                _ => "class"
            },
            ns = type.ContainingNamespace?.ToDisplayString() ?? "",
            outer = type.ContainingType != null ? Id(type.ContainingType) : null,
            file,
            group,
            line = decl.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
            isAbstract = type.IsAbstract && type.TypeKind == TypeKind.Class,
            isStatic = type.IsStatic,
            baseTypes,
            unityBase = type.BaseType != null && !IsOurs(type.BaseType) && type.BaseType.SpecialType == SpecialType.None
                ? type.BaseType.Name : null,
            summary = Summary(type),
            isNew = oldTypes != null && !oldTypes.Contains(typeId),
            hasNewMembers,
            members,
        });
    }
}

var json = JsonSerializer.Serialize(new
{
    generatedAt = DateTime.UtcNow.ToString("o"),
    commit = Environment.GetEnvironmentVariable("GITHUB_SHA") ?? "",
    repo = Environment.GetEnvironmentVariable("GITHUB_REPOSITORY") ?? "",
    sourceRoot = (args.Length > 0 ? args[0] : "Assets/Scripts").Replace('\\', '/').TrimEnd('/'),
    // The commit that last changed the code; "new" means new in that commit.
    change = new
    {
        sha = Environment.GetEnvironmentVariable("CHANGE_SHA") ?? "",
        message = Environment.GetEnvironmentVariable("CHANGE_MSG") ?? "",
        date = Environment.GetEnvironmentVariable("CHANGE_DATE") ?? "",
        compared = previousDir != null,
    },
    types,
    edges = edges.Select(e => new { from = e.Key.from, to = e.Key.to, kind = e.Key.kind, count = e.Value }),
}, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
File.WriteAllText(outputPath, json);
Console.WriteLine($"codemap: {types.Count} types, {edges.Count} links -> {outputPath}");
return 0;

// Records one reference from a member body: calls, property/field reads, type mentions, AddComponent<T>/new T().
void Collect(SyntaxNode node, SemanticModel model, string typeId, SortedSet<string> refs)
{
    if (node is GenericNameSyntax g && g.Identifier.Text == "AddComponent")
    {
        foreach (var arg in g.TypeArgumentList.Arguments)
            if (model.GetTypeInfo(arg).Type is INamedTypeSymbol t && IsOurs(t))
            {
                Edge(typeId, Id(t), "creates");
                refs.Add(Id(t));
            }
        return;
    }
    if (node is ObjectCreationExpressionSyntax oc && model.GetTypeInfo(oc).Type is INamedTypeSymbol created && IsOurs(created))
    {
        if (Id(created) != typeId) Edge(typeId, Id(created), "creates");
        refs.Add(Id(created));
        return;
    }
    if (node is not SimpleNameSyntax name) return;

    var info = model.GetSymbolInfo(name);
    var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
    switch (symbol)
    {
        case IMethodSymbol ms when ms.MethodKind is MethodKind.Ordinary or MethodKind.ReducedExtension:
        case IPropertySymbol:
        case IFieldSymbol:
            var owner = symbol.ContainingType;
            if (owner == null || !IsOurs(owner)) return;
            var target = symbol is IMethodSymbol { ReducedFrom: { } r } ? r : symbol;
            refs.Add($"{Id(owner)}.{target.Name}");
            if (Id(owner) != typeId)
                Edge(typeId, Id(owner), symbol is IMethodSymbol ? "calls" : "uses");
            break;
        case INamedTypeSymbol t when IsOurs(t) && Id(t) != typeId:
            Edge(typeId, Id(t), "uses");
            break;
    }
}

// Calls to our own methods in the order they run (inner calls before the call that uses their result),
// flagged when they only run sometimes (if/switch/?:/&&/?.), repeat (loops) or run later (lambdas).
List<object> Calls(MemberDeclarationSyntax member, SemanticModel model)
{
    var list = new List<object>();
    foreach (var inv in member.DescendantNodes().OfType<InvocationExpressionSyntax>().OrderBy(i => i.Span.End))
    {
        var info = model.GetSymbolInfo(inv);
        if ((info.Symbol ?? info.CandidateSymbols.FirstOrDefault()) is not IMethodSymbol ms) continue;
        var target = ms.ReducedFrom ?? ms;
        var owner = target.ContainingType;
        if (owner == null || !IsOurs(owner) || target.MethodKind != MethodKind.Ordinary) continue;

        bool cond = false, loop = false, later = false;
        SyntaxNode child = inv;
        for (var p = inv.Parent; p != null && p != member; child = p, p = p.Parent)
        {
            switch (p)
            {
                case IfStatementSyntax i when child != i.Condition:
                case ElseClauseSyntax:
                case SwitchSectionSyntax:
                case SwitchExpressionArmSyntax:
                case CatchClauseSyntax:
                case ConditionalExpressionSyntax c when child != c.Condition:
                case ConditionalAccessExpressionSyntax ca when child == ca.WhenNotNull:
                case BinaryExpressionSyntax b when child == b.Right && (b.IsKind(SyntaxKind.LogicalAndExpression)
                    || b.IsKind(SyntaxKind.LogicalOrExpression) || b.IsKind(SyntaxKind.CoalesceExpression)):
                    cond = true;
                    break;
                case ForStatementSyntax:
                case ForEachStatementSyntax:
                case WhileStatementSyntax:
                case DoStatementSyntax:
                    loop = true;
                    break;
                case AnonymousFunctionExpressionSyntax:
                case LocalFunctionStatementSyntax:
                    later = true;
                    break;
            }
        }
        list.Add(new { to = $"{Id(owner)}.{target.Name}", cond, loop, later, line = inv.GetLocation().GetLineSpan().StartLinePosition.Line + 1 });
    }
    return list;
}

static string MemberKey(string typeId, string name, int parameterCount) => $"{typeId}.{name}/{parameterCount}";

// Class and member names of an older copy of the code, read from syntax alone (no compile needed).
static (HashSet<string> types, HashSet<string> members) SyntaxKeys(string dir, CSharpParseOptions options)
{
    var typeKeys = new HashSet<string>();
    var memberKeys = new HashSet<string>();
    foreach (var path in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
    {
        var root = CSharpSyntaxTree.ParseText(File.ReadAllText(path), options).GetRoot();
        foreach (var decl in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
        {
            var parts = new List<string>();
            for (SyntaxNode n = decl; n != null; n = n.Parent)
            {
                if (n is BaseTypeDeclarationSyntax t)
                    parts.Insert(0, t.Identifier.Text + ((t as TypeDeclarationSyntax)?.TypeParameterList?.ToString() ?? ""));
                else if (n is BaseNamespaceDeclarationSyntax ns)
                    parts.Insert(0, ns.Name.ToString());
            }
            var id = string.Join(".", parts);
            typeKeys.Add(id);
            IEnumerable<MemberDeclarationSyntax> members = decl switch
            {
                TypeDeclarationSyntax t => t.Members,
                EnumDeclarationSyntax e => e.Members,
                _ => Enumerable.Empty<MemberDeclarationSyntax>()
            };
            foreach (var m in members)
            {
                switch (m)
                {
                    case MethodDeclarationSyntax md: memberKeys.Add(MemberKey(id, md.Identifier.Text, md.ParameterList.Parameters.Count)); break;
                    case ConstructorDeclarationSyntax cd: memberKeys.Add(MemberKey(id, decl.Identifier.Text, cd.ParameterList.Parameters.Count)); break;
                    case PropertyDeclarationSyntax pd: memberKeys.Add(MemberKey(id, pd.Identifier.Text, -1)); break;
                    case EventDeclarationSyntax ed: memberKeys.Add(MemberKey(id, ed.Identifier.Text, -1)); break;
                    case EnumMemberDeclarationSyntax em: memberKeys.Add(MemberKey(id, em.Identifier.Text, -1)); break;
                    case BaseFieldDeclarationSyntax fd:
                        foreach (var v in fd.Declaration.Variables) memberKeys.Add(MemberKey(id, v.Identifier.Text, -1));
                        break;
                }
            }
        }
    }
    return (typeKeys, memberKeys);
}

void Edge(string from, string to, string kind)
{
    var key = (from, to, kind);
    edges[key] = edges.GetValueOrDefault(key) + 1;
}

static IEnumerable<ISymbol> DeclaredSymbols(MemberDeclarationSyntax m, SemanticModel model) => m switch
{
    BaseFieldDeclarationSyntax f => f.Declaration.Variables.Select(v => model.GetDeclaredSymbol(v)).Where(s => s != null)!,
    _ => new[] { model.GetDeclaredSymbol(m) }.Where(s => s != null)!
};

static string Kind(ISymbol s) => s switch
{
    IMethodSymbol { MethodKind: MethodKind.Constructor } => "constructor",
    IMethodSymbol { MethodKind: MethodKind.Ordinary } => "method",
    IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator or MethodKind.Conversion } => "method",
    IPropertySymbol => "property",
    IFieldSymbol { ContainingType.TypeKind: TypeKind.Enum } => "enumMember",
    IFieldSymbol f => f.IsConst ? "constant" : "field",
    IEventSymbol => "event",
    _ => null
};

static string Signature(ISymbol s) => s.ToDisplayString(new SymbolDisplayFormat(
    typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameOnly,
    genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
    memberOptions: SymbolDisplayMemberOptions.IncludeParameters | SymbolDisplayMemberOptions.IncludeType,
    parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName
        | SymbolDisplayParameterOptions.IncludeDefaultValue | SymbolDisplayParameterOptions.IncludeParamsRefOut,
    miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes
        | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier));

static string Summary(ISymbol s)
{
    var xml = s.GetDocumentationCommentXml();
    if (string.IsNullOrWhiteSpace(xml)) return "";
    try
    {
        var summary = XElement.Parse(xml).Element("summary");
        if (summary == null) return "";
        var text = string.Concat(summary.Nodes().Select(n => n is XElement e
            ? (string)e.Attribute("cref") ?? (string)e.Attribute("name") ?? e.Value
            : n.ToString()));
        return Regex.Replace(System.Net.WebUtility.HtmlDecode(text), @"\s+", " ").Trim();
    }
    catch (System.Xml.XmlException)
    {
        return "";
    }
}

static IEnumerable<INamedTypeSymbol> TypeAndArgs(ITypeSymbol t) => t switch
{
    IArrayTypeSymbol a => TypeAndArgs(a.ElementType),
    INamedTypeSymbol n => new[] { n.OriginalDefinition }.Concat(n.TypeArguments.SelectMany(TypeAndArgs)),
    _ => Enumerable.Empty<INamedTypeSymbol>()
};

bool IsOurs(ITypeSymbol t) => t.Locations.Any(l => l.IsInSource && l.SourceTree != unityStub);

static string Id(ITypeSymbol t) => t.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
