using System.Reflection;

// Plain Assembly.LoadFrom fails here: ATAS.Indicators.dll depends on WPF assemblies
// (WindowsBase, PresentationCore) that live in the WindowsDesktop shared framework,
// not next to the ATAS dlls, so the CLR can't resolve them for execution.
// MetadataLoadContext sidesteps this: it only reads metadata, never executes code,
// so it doesn't need the dependencies to actually be loadable - just findable on disk.

var atas = @"C:\Program Files (x86)\ATAS Platform";
var netCoreRef = @"C:\Program Files\dotnet\packs\Microsoft.NETCore.App.Ref\10.0.10\ref\net10.0";
var windowsDesktopRef = @"C:\Program Files\dotnet\packs\Microsoft.WindowsDesktop.App.Ref\10.0.10\ref\net10.0";
var netCoreShared = @"C:\Program Files\dotnet\shared\Microsoft.NETCore.App\10.0.10";

var paths = new List<string>();
paths.AddRange(Directory.GetFiles(atas, "*.dll"));
paths.AddRange(Directory.GetFiles(netCoreRef, "*.dll"));
paths.AddRange(Directory.GetFiles(windowsDesktopRef, "*.dll"));
paths.Add(Path.Combine(netCoreShared, "System.Private.CoreLib.dll"));

var resolver = new PathAssemblyResolver(paths);
using var mlc = new MetadataLoadContext(resolver, coreAssemblyName: "System.Private.CoreLib");

var indicators = mlc.LoadFromAssemblyPath(Path.Combine(atas, "ATAS.Indicators.dll"));
var indicatorsTechnical = mlc.LoadFromAssemblyPath(Path.Combine(atas, "ATAS.Indicators.Technical.dll"));
var rendering = mlc.LoadFromAssemblyPath(Path.Combine(atas, "OFT.Rendering.dll"));
var attributes = mlc.LoadFromAssemblyPath(Path.Combine(atas, "OFT.Attributes.dll"));
var dataFeedsCore = mlc.LoadFromAssemblyPath(Path.Combine(atas, "ATAS.DataFeedsCore.dll"));

var allAsms = new[] { indicators, indicatorsTechnical, rendering, attributes, dataFeedsCore };

Type? FindType(string name) =>
    allAsms.SelectMany(a => a.GetTypes()).FirstOrDefault(t => t.Name == name);

Console.WriteLine("### PART 1: public instance members declared directly on the named type\n");

string[] wanted = ["Indicator", "IndicatorCandle", "PriceVolumeInfo", "InstrumentInfo"];

foreach (var name in wanted)
{
    var t = indicators.GetTypes().FirstOrDefault(x => x.Name == name);
    if (t is null) { Console.WriteLine($"### {name}: NOT FOUND"); continue; }

    Console.WriteLine($"### {t.FullName}  (base: {t.BaseType?.Name})");
    foreach (var m in t.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                       .OrderBy(m => m.Name))
        Console.WriteLine($"  {m.MemberType,-8} {m}");
    Console.WriteLine();
}

foreach (var name in new[] { "RenderContext", "RenderPen", "RenderFont" })
{
    var t = rendering.GetTypes().FirstOrDefault(x => x.Name == name);
    if (t is null) { Console.WriteLine($"### {name}: NOT FOUND"); continue; }
    Console.WriteLine($"### {t.FullName}");
    foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                       .OrderBy(m => m.Name))
        Console.WriteLine($"  {m}");
    Console.WriteLine();
}

Console.WriteLine("\n### PART 2: Indicator's full base-type chain\n");

var indicatorType = FindType("Indicator")!;
for (var t = (Type?)indicatorType; t is not null; t = t.BaseType)
    Console.WriteLine($"  {t.FullName}  ({t.Assembly.GetName().Name})");

Console.WriteLine("\n### PART 3: OnCalculate / OnRender / GetCandle / SubscribeToDrawingEvents across the whole hierarchy (public+protected, declared at any level)\n");

string[] members = ["OnCalculate", "OnRender", "GetCandle", "SubscribeToDrawingEvents", "DrawingLayouts", "Container", "Region"];

for (var t = (Type?)indicatorType; t is not null; t = t.BaseType)
{
    var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
    foreach (var m in t.GetMembers(flags))
    {
        if (members.Any(name => m.Name.Contains(name, StringComparison.Ordinal)))
            Console.WriteLine($"  [{t.Name}] {m.MemberType,-8} {m}");
    }
}

Console.WriteLine("\n### PART 4: DrawingLayouts type\n");
var drawingLayouts = FindType("DrawingLayouts");
if (drawingLayouts is null)
{
    Console.WriteLine("  NOT FOUND by exact name; searching all types containing 'DrawingLayout'");
    foreach (var t in allAsms.SelectMany(a => a.GetTypes()).Where(t => t.Name.Contains("DrawingLayout")))
        Console.WriteLine($"  {t.FullName}  ({t.Assembly.GetName().Name}, IsEnum={t.IsEnum})");
}
else
{
    Console.WriteLine($"  {drawingLayouts.FullName}  (IsEnum={drawingLayouts.IsEnum}, IsValueType={drawingLayouts.IsValueType}, base={drawingLayouts.BaseType?.FullName})");
    Console.WriteLine("  static public/internal fields:");
    foreach (var f in drawingLayouts.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
        Console.WriteLine($"    {f.FieldType.Name} {f.Name}");
    Console.WriteLine("  static public/internal properties:");
    foreach (var p in drawingLayouts.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
        Console.WriteLine($"    {p.PropertyType.Name} {p.Name}");
    Console.WriteLine("  instance members:");
    foreach (var m in drawingLayouts.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        Console.WriteLine($"    {m.MemberType,-8} {m}");
}

Console.WriteLine("\n### PART 5: IChart interface (ChartInfo type) - looking for GetYByPrice\n");
var iChart = FindType("IChart");
if (iChart is null) Console.WriteLine("  NOT FOUND");
else
{
    Console.WriteLine($"  {iChart.FullName}");
    foreach (var m in iChart.GetMembers(BindingFlags.Public | BindingFlags.Instance))
        Console.WriteLine($"    {m.MemberType,-8} {m}");
}

Console.WriteLine("\n### PART 6: DisplayNameAttribute location\n");
var displayNameAttr = allAsms.SelectMany(a => a.GetTypes()).Where(t => t.Name is "DisplayNameAttribute" or "DisplayName").ToList();
foreach (var t in displayNameAttr)
    Console.WriteLine($"  {t.FullName}  ({t.Assembly.GetName().Name})");

Console.WriteLine("\n### PART 7: Indicator constructors\n");
foreach (var c in indicatorType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
    Console.WriteLine($"  {c}");

Console.WriteLine("\n### PART 8: EnableCustomDrawing / DenyToChangePanel across hierarchy\n");
for (var t = (Type?)indicatorType; t is not null; t = t.BaseType)
{
    var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
    foreach (var m in t.GetMembers(flags))
    {
        if (m.Name.Contains("EnableCustomDrawing", StringComparison.Ordinal) ||
            m.Name.Contains("DenyToChangePanel", StringComparison.Ordinal))
            Console.WriteLine($"  [{t.Name}] {m.MemberType,-8} {m}");
    }
}

Console.WriteLine("\n### PART 9: TickSize / InstrumentInfo access from the indicator side (across whole hierarchy + IIndicatorContainer)\n");
for (var t = (Type?)indicatorType; t is not null; t = t.BaseType)
{
    var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
    foreach (var m in t.GetMembers(flags))
    {
        if (m.Name.Contains("TickSize", StringComparison.Ordinal) ||
            m.Name.Contains("InstrumentInfo", StringComparison.Ordinal) ||
            m.Name.Contains("TimeZone", StringComparison.Ordinal))
            Console.WriteLine($"  [{t.Name}] {m.MemberType,-8} {m}");
    }
}

var iIndicatorContainer = FindType("IIndicatorContainer");
if (iIndicatorContainer is not null)
{
    Console.WriteLine($"  --- {iIndicatorContainer.FullName} members ---");
    foreach (var m in iIndicatorContainer.GetMembers(BindingFlags.Public | BindingFlags.Instance))
        Console.WriteLine($"    {m.MemberType,-8} {m}");
}

Console.WriteLine("\n  --- any type anywhere with 'TickSize' member ---");
foreach (var t in allAsms.SelectMany(a => a.GetTypes()))
{
    foreach (var m in t.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
        if (m.Name is "TickSize" or "get_TickSize")
            Console.WriteLine($"  [{t.FullName}] {m.MemberType,-8} {m}");
    }
}

Console.WriteLine("\n### PART 10: All public types in OFT.Attributes.dll\n");
foreach (var t in attributes.GetTypes().Where(t => t.IsPublic).OrderBy(t => t.FullName))
    Console.WriteLine($"  {t.FullName}");

Console.WriteLine("\n### PART 11: Attributes applied to a real Indicator subclass in ATAS.Indicators.Technical, to see real usage pattern\n");
var sampleIndicator = indicatorsTechnical.GetTypes()
    .Where(t => t.IsClass && !t.IsAbstract && t.IsPublic)
    .FirstOrDefault(t =>
    {
        for (var bt = t.BaseType; bt is not null; bt = bt.BaseType)
            if (bt.Name == "Indicator") return true;
        return false;
    });
if (sampleIndicator is null)
{
    Console.WriteLine("  NOT FOUND - no public Indicator subclass located; listing first 10 public classes instead");
    foreach (var t in indicatorsTechnical.GetTypes().Where(t => t.IsClass && t.IsPublic).Take(10))
        Console.WriteLine($"  {t.FullName}  (base: {t.BaseType?.FullName})");
}
else
{
    Console.WriteLine($"  Sample type: {sampleIndicator.FullName}");
    foreach (var ca in sampleIndicator.GetCustomAttributesData())
    {
        var ctorArgs = string.Join(", ", ca.ConstructorArguments.Select(a => a.ToString()));
        Console.WriteLine($"    [{ca.AttributeType.FullName}({ctorArgs})]");
    }
}

Console.WriteLine("\n### PART 12: Does System.ComponentModel.DisplayNameAttribute exist and resolve? (BCL attribute, not OFT-specific)\n");
var dnAttr = mlc.CoreAssembly!.GetType("System.ComponentModel.DisplayNameAttribute")
             ?? allAsms.Select(a => a.GetType("System.ComponentModel.DisplayNameAttribute")).FirstOrDefault(t => t is not null);
Console.WriteLine(dnAttr is null ? "  Not resolvable from loaded assemblies (expected - it lives in System.ComponentModel.Primitives, not loaded here)." : $"  Found: {dnAttr.FullName}");

Console.WriteLine("\n### PART 13: IChartCoordinatesManager (GetYByPrice?) and IContainer/IIndicatorContainer.Region shape\n");
var coordManager = FindType("IChartCoordinatesManager");
if (coordManager is null) Console.WriteLine("  IChartCoordinatesManager NOT FOUND");
else
{
    Console.WriteLine($"  {coordManager.FullName}");
    foreach (var m in coordManager.GetMembers(BindingFlags.Public | BindingFlags.Instance))
        Console.WriteLine($"    {m.MemberType,-8} {m}");
}

var iContainerType = FindType("IContainer");
if (iContainerType is null) Console.WriteLine("  IContainer NOT FOUND");
else
{
    Console.WriteLine($"\n  {iContainerType.FullName}");
    foreach (var m in iContainerType.GetMembers(BindingFlags.Public | BindingFlags.Instance))
        Console.WriteLine($"    {m.MemberType,-8} {m}");
}

Console.WriteLine("\n### PART 14: OnCalculate / OnRender exact modifiers (virtual/abstract/family)\n");
var baseIndicatorType = FindType("BaseIndicator")!;
var onCalc = baseIndicatorType.GetMethod("OnCalculate", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
if (onCalc is not null)
    Console.WriteLine($"  OnCalculate: IsVirtual={onCalc.IsVirtual}, IsAbstract={onCalc.IsAbstract}, IsFamily={onCalc.IsFamily}, IsPublic={onCalc.IsPublic}, IsFamilyOrAssembly={onCalc.IsFamilyOrAssembly}");
var extendedIndicatorType = FindType("ExtendedIndicator")!;
var onRender = extendedIndicatorType.GetMethod("OnRender", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
if (onRender is not null)
    Console.WriteLine($"  OnRender: IsVirtual={onRender.IsVirtual}, IsAbstract={onRender.IsAbstract}, IsFamily={onRender.IsFamily}, IsPublic={onRender.IsPublic}, IsFamilyOrAssembly={onRender.IsFamilyOrAssembly}");
var getCandle = extendedIndicatorType.GetMethod("GetCandle", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
if (getCandle is not null)
    Console.WriteLine($"  GetCandle: IsVirtual={getCandle.IsVirtual}, IsFamily={getCandle.IsFamily}, IsPublic={getCandle.IsPublic}");

Console.WriteLine("\n### PART 15: search everywhere for GetYBy* (price->pixel conversion), since GetYByPrice was not found on IChart\n");
foreach (var t in allAsms.SelectMany(a => a.GetTypes()))
{
    foreach (var m in t.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
        if (m.Name.StartsWith("GetYBy", StringComparison.Ordinal) || m.Name.StartsWith("GetXBy", StringComparison.Ordinal))
            Console.WriteLine($"  [{t.FullName}] {m.MemberType,-8} {m}");
    }
}

Console.WriteLine("\n### PART 16: IInstrumentInfo members (TimeZone?)\n");
var iInstrumentInfo = FindType("IInstrumentInfo");
if (iInstrumentInfo is null) Console.WriteLine("  NOT FOUND");
else
    foreach (var m in iInstrumentInfo.GetMembers(BindingFlags.Public | BindingFlags.Instance))
        Console.WriteLine($"    {m.MemberType,-8} {m}");
