using TufixCp.Domain.Latches;

namespace TufixCp.Domain.Components;

/// <summary>
/// Aggregate root for one protected component on one vehicle. Immutable by design:
/// every mutation returns a new instance, so snapshots are free and rollback is trivial.
/// </summary>
public sealed record VehicleComponent(
    string ComponentId,
    string Vin,
    string HardwareUid,
    ComponentState State,
    ComponentLatches Latches,
    IReadOnlyDictionary<string, string> Configuration,
    string? PairingCertificateSerial,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset LastTransitionAtUtc)
{
    public static VehicleComponent CreateNew(string componentId, string vin, string hardwareUid)
    {
        if (string.IsNullOrWhiteSpace(componentId))
            throw new ArgumentException("Component id is required.", nameof(componentId));
        if (string.IsNullOrWhiteSpace(vin) || vin.Trim().Length != 17)
            throw new ArgumentException("VIN must be exactly 17 characters.", nameof(vin));
        if (string.IsNullOrWhiteSpace(hardwareUid))
            throw new ArgumentException("Hardware UID is required.", nameof(hardwareUid));

        return new VehicleComponent(
            componentId.Trim(),
            vin.Trim().ToUpperInvariant(),
            hardwareUid.Trim().ToUpperInvariant(),
            ComponentState.Unpaired,
            ComponentLatches.Empty,
            new Dictionary<string, string>(),
            null,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);
    }

    public VehicleComponent WithState(ComponentState newState) =>
        this with { State = newState, LastTransitionAtUtc = DateTimeOffset.UtcNow };

    public VehicleComponent WithLatches(ComponentLatches latches) =>
        this with { Latches = latches };

    public VehicleComponent WithPairingCertificateSerial(string serial) =>
        this with { PairingCertificateSerial = serial };

    public VehicleComponent WithConfiguration(string key, string value)
    {
        var next = new Dictionary<string, string>(Configuration) { [key] = value };
        return this with { Configuration = next };
    }
}
