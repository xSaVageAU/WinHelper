namespace WinHelper.Core.Analysis;

/// <summary>Plain meanings for the Windows Update errors that come up most.</summary>
public static class UpdateErrorCodes
{
    private static readonly Dictionary<uint, string> Known = new()
    {
        [0x800F0922] = "the final install step failed; often the hidden EFI boot partition is nearly full, sometimes damaged system files",
        [0x80070070] = "not enough disk space",
        [0x800F081F] = "files needed for the repair or update are missing",
        [0x800F0831] = "damaged component store: a previous update is missing",
        [0x80073712] = "damaged component store (WinSxS)",
        [0x80073701] = "damaged component store: a required component is missing",
        [0x800F0982] = "damaged component store: no matching component to update",
        [0x800F0988] = "the update doesn't match the installed files; the component store may need repair",
        [0x800F0900] = "damaged update metadata",
        [0x80070002] = "a file the update needs is missing",
        [0x80070003] = "a folder the update needs is missing",
        [0x80070005] = "access denied; security software or permissions may be blocking it",
        [0x80070020] = "a file was in use by another program, often security software",
        [0x8007000D] = "damaged or unreadable update data",
        [0x80070490] = "a required component was not found; possible component store damage",
        [0x8007045B] = "the PC was shutting down during the install",
        [0x800705B4] = "a step took too long and timed out",
        [0x80070643] = "an installer failed; for recovery updates, the recovery partition is often too small",
        [0x80242016] = "the update was not in the expected state after the restart; it was probably rolled back",
        [0x8024200B] = "the update's installer failed",
        [0x80240022] = "every update in the batch failed",
        [0x80240034] = "the update failed to download",
        [0x80246007] = "the update was not downloaded",
        [0x80072EE2] = "the connection to the update servers timed out",
        [0xC1900101] = "a feature update was rolled back, usually because of a driver",
        [0xC1900107] = "clean-up from an earlier upgrade is still waiting; a restart is needed",
        [0xC1900200] = "the PC doesn't meet the requirements for this version of Windows",
        [0xC1900208] = "an installed app is incompatible with this version of Windows",
    };

    public static string Describe(int hresult) => Describe(unchecked((uint)hresult));

    public static string Describe(uint code) =>
        Known.TryGetValue(code, out var meaning) ? $"0x{code:X8} ({meaning})" : $"0x{code:X8}";
}
