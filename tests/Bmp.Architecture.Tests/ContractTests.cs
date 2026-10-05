using Mono.Cecil;

namespace Bmp.Architecture.Tests;

/// <summary>Requests never carry the tenant (ISO-2, AR-16, R3).</summary>
public sealed class ContractTests
{
    private const string CommandInterface = "Bmp.Application.Abstractions.Messaging.ICommand`1";
    private const string QueryInterface = "Bmp.Application.Abstractions.Messaging.IQuery`1";

    [Fact]
    public void Messaging_interfaces_exist()
    {
        var names = Il.Types(Il.Application).Select(t => t.FullName).ToList();

        names.ShouldContain(CommandInterface);
        names.ShouldContain(QueryInterface);
    }

    [Fact]
    public void Commands_queries_and_contracts_have_no_ActivityId()
    {
        var requests = Il.Types(Il.Application)
            .Where(t => t.Interfaces.Any(i => i.InterfaceType.GetElementType().FullName is CommandInterface or QueryInterface))
            .Concat(Il.Types(Il.Contracts).Where(t => t.IsPublic || t.IsNestedPublic));

        requests
            .Where(HasActivityId)
            .Select(t => t.FullName)
            .ShouldBeEmpty();
    }

    private static bool HasActivityId(TypeDefinition type) =>
        type.Properties.Any(p => p.Name.Equals("ActivityId", StringComparison.OrdinalIgnoreCase))
        || type.Fields.Any(f => f.Name.Contains("ActivityId", StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void Every_handler_declares_exactly_one_authorization_attribute()
    {
        // ROL-6, Architecture §5.2: no handler is reachable without saying who may call it.
        string[] markers = ["RequiresPermissionAttribute", "AnyAuthenticatedMemberAttribute", "PlatformAdminOnlyAttribute", "AuthenticatedUserAttribute"];

        var handlers = Il.Types(Il.Application)
            .Where(t => t.IsClass && !t.IsAbstract && t.Name.EndsWith("Handler", StringComparison.Ordinal) && !t.IsNested)
            .ToList();

        handlers.ShouldNotBeEmpty();
        handlers
            .Where(t => t.CustomAttributes.Count(a => markers.Contains(a.AttributeType.Name)) != 1)
            .Select(t => t.FullName)
            .ShouldBeEmpty();
    }

    /// <summary>Command handlers that may skip an explicit audit entry, each with the reason.</summary>
    private static readonly Dictionary<string, string> AuditExcused = [];

    [Fact]
    public void Every_command_handler_can_write_an_audit_entry()
    {
        // AUD-2, Rules §13.1: a handler that changes state takes IAuditWriter, so an explicit entry cannot be forgotten
        // by construction. Field-level entries of IAudited entities are automatic and do not replace the business action.
        var commandHandlers = Il.Types(Il.Application)
            .Where(t => t.IsClass && !t.IsAbstract && !t.HasGenericParameters)
            .Where(t => t.Interfaces
                .Select(i => i.InterfaceType)
                .OfType<GenericInstanceType>()
                .Any(g => g.ElementType.FullName == "Bmp.Application.Abstractions.Messaging.IHandler`2"
                    && g.GenericArguments[0].Resolve() is { } request
                    && request.Interfaces.Any(i => i.InterfaceType.GetElementType().FullName == CommandInterface)))
            .ToList();

        commandHandlers.ShouldNotBeEmpty();
        commandHandlers
            .Where(t => !AuditExcused.ContainsKey(t.FullName))
            .Where(t => !t.Methods.Where(m => m.IsConstructor).Any(m => m.Parameters.Any(p => p.ParameterType.FullName == "Bmp.Application.Abstractions.IAuditWriter")))
            .Select(t => t.FullName)
            .ShouldBeEmpty();
    }
}
