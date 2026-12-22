using Mono.Cecil;

namespace DataRelay.Architecture.Tests;

// What the compiled code says about the types it names, read with Cecil, for
// the tests that hold a boundary below the level of a namespace.
internal static class CompiledTypes
{
    // Every type a compiled type names: what it derives from and holds, and
    // what its methods take, give back, keep and call, with the types a
    // generic call is given, generic arguments and arrays opened up.
    internal static IEnumerable<TypeReference> NamedBy(TypeDefinition type)
    {
        IEnumerable<TypeReference?> named =
        [
            type.BaseType,
            .. type.Interfaces.Select(each => each.InterfaceType),
            .. type.Fields.Select(field => field.FieldType),
            .. type.Methods.SelectMany(method => (IEnumerable<TypeReference?>)
            [
                method.ReturnType,
                .. method.Parameters.Select(parameter => parameter.ParameterType),
                .. method.HasBody ? method.Body.Variables.Select(variable => variable.VariableType) : [],
                .. method.HasBody ? method.Body.Instructions.Select(instruction => instruction.Operand switch
                {
                    TypeReference operand => operand,
                    MemberReference member => member.DeclaringType,
                    _ => null
                }) : [],
                .. method.HasBody ? method.Body.Instructions.Select(instruction => instruction.Operand).OfType<GenericInstanceMethod>().SelectMany(generic => generic.GenericArguments) : []
            ])
        ];
        return named.OfType<TypeReference>().SelectMany(Opened);
    }

    private static IEnumerable<TypeReference> Opened(TypeReference type) => type switch
    {
        GenericInstanceType generic => [.. Opened(generic.ElementType), .. generic.GenericArguments.SelectMany(Opened)],
        TypeSpecification specification => Opened(specification.ElementType),
        _ => [type]
    };

    internal static TypeDefinition Outermost(TypeDefinition type) => type.DeclaringType is { } outer ? Outermost(outer) : type;

    // The namespace of the outermost type a reference names, so a closure or
    // a nested shape counts where its enclosing type lives.
    internal static string NamespaceOf(TypeReference type) => type.DeclaringType is { } outer ? NamespaceOf(outer) : type.Namespace;
}
