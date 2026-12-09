namespace TomasAI.IFM.Framework.Storage;

/// <summary>Excludes a mode-specific repository from assembly-wide default registration.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ExplicitRepositoryRegistrationAttribute : Attribute;
