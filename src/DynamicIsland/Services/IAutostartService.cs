namespace DynamicIsland.Services;

/// <summary>"Start with Windows" for the current user (HKCU Run key). The registry is the only source of truth.</summary>
public interface IAutostartService
{
    /// <summary>
    /// Read from the registry on every access (never cached): true when the Run entry points to this exe
    /// and it is not disabled in Task Manager's startup list.
    /// </summary>
    bool IsEnabled { get; }

    /// <summary>Registers this exe to start at sign-in. Failures are logged, never thrown.</summary>
    void Enable();

    /// <summary>Removes the registration. Failures are logged, never thrown.</summary>
    void Disable();
}
