namespace Pricing.Stage10Boundaries.Domain;

// The domain of this stage is the Stage 09 model, unchanged. A boundary is drawn around
// a model, not through it, so the only thing the domain gains here is the identity by
// which an order is found again. Nothing in this namespace, or in Stage09Domain, refers
// to the Application or Adapters namespaces; a test asserts it.

#region stage10-domain-order-id
public readonly record struct OrderId(string Value)
{
    public override string ToString() => Value;
}
#endregion
