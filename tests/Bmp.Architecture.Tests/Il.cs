using Mono.Cecil;

namespace Bmp.Architecture.Tests;

/// <summary>IL inspection over the compiled production assemblies (Architecture §14).</summary>
internal static class Il
{
    public const string Domain = "Bmp.Domain";
    public const string Application = "Bmp.Application";
    public const string Infrastructure = "Bmp.Infrastructure";
    public const string Contracts = "Bmp.Contracts";
    public const string Web = "Bmp.Web";
    public const string Api = "Bmp.Api";
    public const string Jobs = "Bmp.Jobs";

    public static readonly string[] All = [Domain, Application, Infrastructure, Contracts, Web, Api, Jobs];
    public static readonly string[] Hosts = [Web, Api, Jobs];

    private static readonly Dictionary<string, ModuleDefinition> Cache = [];
    private static readonly Lock CacheLock = new();

    public static ModuleDefinition Load(string assembly)
    {
        lock (CacheLock)
        {
            if (!Cache.TryGetValue(assembly, out var module))
            {
                var path = Path.Combine(AppContext.BaseDirectory, assembly + ".dll");
                module = ModuleDefinition.ReadModule(path, new ReaderParameters { ReadSymbols = false });
                Cache[assembly] = module;
            }

            return module;
        }
    }

    public static IEnumerable<string> ReferencedAssemblies(string assembly) =>
        Load(assembly).AssemblyReferences.Select(r => r.Name);

    public static IEnumerable<TypeDefinition> Types(string assembly) =>
        Load(assembly).Types.SelectMany(Flatten);

    /// <summary>The top-level type that owns a nested, lambda or async state-machine type.</summary>
    public static TypeDefinition Owner(TypeDefinition type)
    {
        while (type.DeclaringType is not null)
        {
            type = type.DeclaringType;
        }

        return type;
    }

    public static IEnumerable<(TypeDefinition Caller, MethodReference Callee)> Calls(string assembly) =>
        from type in Types(assembly)
        from method in type.Methods
        where method.HasBody
        from instruction in method.Body.Instructions
        where instruction.Operand is MethodReference
        select (Owner(type), (MethodReference)instruction.Operand);

    /// <summary>Every type a type touches: base, interfaces, fields, signatures and IL operands.</summary>
    public static IEnumerable<TypeReference> ReferencedTypes(TypeDefinition type)
    {
        if (type.BaseType is not null)
        {
            yield return type.BaseType;
        }

        foreach (var i in type.Interfaces)
        {
            yield return i.InterfaceType;
        }

        foreach (var f in type.Fields)
        {
            yield return f.FieldType;
        }

        foreach (var p in type.Properties)
        {
            yield return p.PropertyType;
        }

        foreach (var m in type.Methods)
        {
            yield return m.ReturnType;
            foreach (var p in m.Parameters)
            {
                yield return p.ParameterType;
            }

            if (!m.HasBody)
            {
                continue;
            }

            foreach (var v in m.Body.Variables)
            {
                yield return v.VariableType;
            }

            foreach (var instruction in m.Body.Instructions)
            {
                switch (instruction.Operand)
                {
                    case TypeReference t:
                        yield return t;
                        break;
                    case MethodReference mr:
                        yield return mr.DeclaringType;
                        break;
                    case FieldReference fr:
                        yield return fr.DeclaringType;
                        break;
                }
            }
        }
    }

    public static string AssemblyOf(TypeReference type)
    {
        var element = type.GetElementType();
        return element.Scope switch
        {
            AssemblyNameReference a => a.Name,
            ModuleDefinition m => m.Assembly.Name.Name,
            _ => element.Scope?.Name ?? string.Empty,
        };
    }

    private static IEnumerable<TypeDefinition> Flatten(TypeDefinition type) =>
        new[] { type }.Concat(type.NestedTypes.SelectMany(Flatten));
}
