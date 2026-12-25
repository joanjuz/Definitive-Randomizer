using System.Collections.Generic;

namespace pk3DS.Core.Modding.Research;

/// <summary>
/// Audit report for one end-to-end custom Move mechanic installation.
/// </summary>
public sealed record CroMoveMechanicInstallReport(
    uint MoveId,
    uint PlaceholderHandlerTarget,
    uint HandlerOffset,
    uint TimingTableOffset,
    int EffectCount,
    CroCodeGrant MechanicGrant,
    IReadOnlyList<CroMechanicEffectPlacement> Effects,
    CroMasterTableAppendReport Table,
    CroPatchSessionReport MechanicSession,
    CroRelocationEditReport Attachment,
    uint FinalPatchCount,
    int OriginalFileSize,
    int FinalFileSize);

/// <summary>
/// Move-specific compatibility wrapper over the generic audited CRO mechanic installer.
/// </summary>
public static class CroMoveMechanicInstaller
{
    private const int StockReferences = 8232, TableReference = 755;
    private const uint StockRodata = 0xFD000;

    /// <summary>
    /// The move registry of a Battle.cro whose .text a mod made longer (USUM Expansion): the same references, with the read-only data a
    /// whole number of pages further on. Any other file gets the original layout, which the installer checks in full.
    /// </summary>
    private static CroMechanicDomainSpec Domain(byte[] cro)
    {
        CroMechanicDomainSpec stock = CroMechanicDomains.MoveUsum;
        if (cro is null || !CroRelocationMap.TryCreate(cro, out CroRelocationMap map, out _) || map.References.Count != StockReferences || map.RodataStart <= StockRodata)
            return stock;
        uint moved = (uint)map.RodataStart - StockRodata;
        return moved % 0x1000 == 0 && map.References[TableReference].TargetAddress == stock.Layout.TableStart + moved
            ? stock with { Layout = stock.Layout with { TableStart = stock.Layout.TableStart + moved } }
            : stock;
    }

    public static bool TryInstall(
        byte[] cro,
        uint moveId,
        CroMechanicRequest mechanic,
        out byte[] updated,
        out CroMoveMechanicInstallReport report,
        out string error)
    {
        updated = null;
        report = null;
        error = string.Empty;

        if (!CroMechanicDomainInstaller.TryInstall(
                cro,
                Domain(cro),
                moveId,
                mechanic,
                out updated,
                out CroMechanicDomainInstallReport generic,
                out error))
        {
            return false;
        }

        report =
            new CroMoveMechanicInstallReport(
                MoveId: moveId,
                PlaceholderHandlerTarget: generic.PlaceholderHandlerTarget,
                HandlerOffset: generic.HandlerOffset,
                TimingTableOffset: generic.TimingTableOffset,
                EffectCount: generic.EffectCount,
                MechanicGrant: generic.MechanicGrant,
                Effects: generic.Effects,
                Table: generic.Table,
                MechanicSession: generic.MechanicSession,
                Attachment: generic.Attachment,
                FinalPatchCount: generic.FinalPatchCount,
                OriginalFileSize: generic.OriginalFileSize,
                FinalFileSize: generic.FinalFileSize);

        return true;
    }
}