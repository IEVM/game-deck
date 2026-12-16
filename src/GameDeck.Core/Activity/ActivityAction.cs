namespace GameDeck.Core.Activity;

/// <summary>What happened. Stored by name, so values may be added in any order.</summary>
public enum ActivityAction
{
    OwnerCreated,
    SignedIn,
    SignInFailed,
    LockedOut,
    PasswordChanged,
    TwoFactorEnabled,
    TwoFactorDisabled,
    RecoveryCodesCreated,
    AccountCreated,
    PasswordReset,
    AccountDisabled,
    AccountEnabled,
    ServerAdopted,
    ServerRenamed,
    ServerRemoved,
    ServerStarted,
    ServerStopped,
    ServerRestarted,
    ServerStartFailed,
    ServerStopFailed,
    ServerRestartFailed,
    PermissionsChanged,
    CapacityLimitsChanged,
    ServerMemoryPlanned,
    ServerGroupChanged,
    UpdateRequested,
}
