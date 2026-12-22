namespace DataRelay.Contracts;

// Marks a property that holds a PLC type as the station's controller names
// it, so the schema of a transaction can list that controller's types there
// and nowhere else.
[AttributeUsage(AttributeTargets.Property)]
public sealed class PlcTypeNameAttribute : Attribute;
