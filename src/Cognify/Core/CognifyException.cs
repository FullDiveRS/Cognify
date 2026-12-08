namespace Cognify.Core;

/// <summary>Base exception type thrown by the Cognify library.</summary>
public class CognifyException : Exception
{
    /// <summary>Thrown for generic library failures; carries a descriptive message.</summary>
    public CognifyException(string message) : base(message) { }
    /// <summary>Thrown for generic library failures that wrap an underlying error; carries the message and the inner exception.</summary>
    public CognifyException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>Thrown when a mind is built or used in an invalid way.</summary>
public sealed class MindConfigurationException : CognifyException
{
    /// <summary>Thrown when a mind is built or used in an invalid way; carries a descriptive message.</summary>
    public MindConfigurationException(string message) : base(message) { }
}

/// <summary>Thrown when persisting or restoring a mind fails.</summary>
public sealed class PersistenceException : CognifyException
{
    /// <summary>Thrown when persisting or restoring a mind fails; carries a descriptive message.</summary>
    public PersistenceException(string message) : base(message) { }
    /// <summary>Thrown when persisting or restoring a mind fails due to an underlying error; carries the message and the inner exception.</summary>
    public PersistenceException(string message, Exception inner) : base(message, inner) { }
}
