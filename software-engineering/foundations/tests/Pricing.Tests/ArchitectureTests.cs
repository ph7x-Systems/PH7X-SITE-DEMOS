using System.Reflection;

namespace Pricing.Tests;

// Dependencies point inward only: Adapters -> Application -> Domain. The check reads the
// compiled assembly: for every type in a namespace it collects the types named by base
// types, interfaces, fields, properties, method and constructor signatures and local
// variables, generic arguments included. It does not read method bodies instruction by
// instruction, so a call to a static method that leaves no local behind is not seen.
public class ArchitectureTests
{
    private const string Domain09 = "Pricing.Stage09Domain";
    private const string Domain10 = "Pricing.Stage10Boundaries.Domain";
    private const string Application = "Pricing.Stage10Boundaries.Application";
    private const string Adapters = "Pricing.Stage10Boundaries.Adapters";

    private static readonly Assembly PricingAssembly = typeof(StageCatalogue).Assembly;

    #region test-architecture-rules
    [Fact]
    public void The_domain_refers_to_nothing_in_the_application_or_the_adapters()
    {
        Assert.DoesNotContain(ReferencesFrom(Domain09), In(Application, Adapters));
        Assert.DoesNotContain(ReferencesFrom(Domain10), In(Application, Adapters));
    }

    [Fact]
    public void The_domain_refers_to_no_other_stage_at_all()
    {
        string[] own = [Domain09, Domain10];

        Assert.DoesNotContain(ReferencesFrom(Domain09, Domain10), type =>
            type.Namespace?.StartsWith("Pricing", StringComparison.Ordinal) == true && !own.Contains(type.Namespace));
    }

    [Fact]
    public void The_application_refers_to_nothing_in_the_adapters()
    {
        Assert.DoesNotContain(ReferencesFrom(Application), In(Adapters));
    }

    // The positive control: the same reading does find the references that are allowed.
    // Without it, a reader that finds nothing would pass the three tests above.
    [Fact]
    public void The_inward_references_exist_and_are_found()
    {
        Assert.Contains(ReferencesFrom(Application), In(Domain09));
        Assert.Contains(ReferencesFrom(Application), In(Domain10));
        Assert.Contains(ReferencesFrom(Adapters), In(Application));
        Assert.Contains(ReferencesFrom(Adapters), In(Domain09));
    }
    #endregion

    #region test-architecture-reflection
    private static Predicate<Type> In(params string[] namespaces) =>
        type => namespaces.Contains(type.Namespace);

    private static HashSet<Type> ReferencesFrom(params string[] namespaces)
    {
        const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        HashSet<Type> found = [];
        foreach (Type type in PricingAssembly.GetTypes().Where(type => namespaces.Contains(type.Namespace)))
        {
            List<Type?> named = [type.BaseType, .. type.GetInterfaces()];
            named.AddRange(type.GetFields(Declared).Select(field => field.FieldType));
            named.AddRange(type.GetProperties(Declared).Select(property => property.PropertyType));
            foreach (MethodBase method in type.GetMethods(Declared).Concat<MethodBase>(type.GetConstructors(Declared)))
            {
                named.AddRange(method.GetParameters().Select(parameter => parameter.ParameterType));
                named.Add((method as MethodInfo)?.ReturnType);
                named.AddRange(method.GetMethodBody()?.LocalVariables.Select(local => local.LocalType) ?? []);
            }

            foreach (Type reference in named.OfType<Type>().SelectMany(Unwrap))
            {
                if (!namespaces.Contains(reference.Namespace)) found.Add(reference);
            }
        }
        return found;
    }

    // List<Order>, Order[] and Order? all name Order.
    private static IEnumerable<Type> Unwrap(Type type)
    {
        if (type.HasElementType) return Unwrap(type.GetElementType()!);
        if (!type.IsGenericType) return [type];
        return type.GetGenericArguments().SelectMany(Unwrap).Append(type.GetGenericTypeDefinition());
    }
    #endregion
}
