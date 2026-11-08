namespace RubiksCube;

/// <summary>Thrown when a facelet string does not describe a real, solvable cube.</summary>
public sealed class InvalidCubeException(string message) : Exception(message);
