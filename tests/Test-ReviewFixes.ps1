$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$source = Get-Content -Raw (Join-Path $root 'ExpeditionFour/CreateTeam/PanelPatches.cs')
$start = $source.IndexOf('if (activeSlot == 0 && index == -1)')
$end = $source.IndexOf('        FPELog.Debug($"OnSelect Patch: Stored selection.')
if ($start -lt 0 -or $end -le $start) { throw 'Selection transaction not found.' }
$transaction = $source.Substring($start, $end - $start).Replace('ValidateSelection(__instance, logic)', 'reject')
$nav = Get-Content -Raw (Join-Path $root 'ExpeditionFour/PartySetupFour_Navigation.cs')
$begin = $nav.IndexOf('public static int FindNextAvailableIndex')
$cycle = $nav.Substring($begin, $nav.LastIndexOf('    }') - $begin)
$logic = Get-Content -Raw (Join-Path $root 'ExpeditionFour/LoadoutManager/FourPersonPartyLogic.cs')
$begin = $logic.IndexOf('public bool CanDepart')
$depart = $logic.Substring($begin, $logic.IndexOf('public int ActiveSelectionSlot') - $begin)
Add-Type @"
using System.Collections.Generic;
public class FamilyMember {
    public float Speed = 1;
    public float GetWalkSpeed() { return Speed; }
}
public static class FpeRuntimeGuards {
    public static bool IsFoodPoisoned(FamilyMember person) { return false; }
}
public class FourPersonPartyLogic {
    public int ActiveSelectionSlot;
    public List<int> SelectedMemberIndices = new List<int>();
    public bool IsIndexSelected(int index) { return SelectedMemberIndices.Contains(index); }
    public System.Func<IList<FamilyMember>, bool> canConfirm;
    private List<FamilyMember> selectedParty = new List<FamilyMember>();
    $cycle
    $depart
}
public static class Safe {
    public static void SetField(SelectionFixture panel, string name, bool value) {
        if (name != "m_routeIsDirty") throw new System.Exception("Unexpected field");
        panel.RouteIsDirty = value;
    }
}
public class SelectionFixture {
    public bool RouteIsDirty;
    public List<int> SelectedMemberIndices = new List<int>();
    public List<int> HighlightedIndices = new List<int>();
    public static bool Select(SelectionFixture logic, int activeSlot, int index, bool reject) {
        var __instance = logic;
        $transaction
        return true;
    }
}
"@
$passed = 0
function Check-Selection($initial, $slot, $index, $reject, $expected, $highlights) {
    $fixture = New-Object SelectionFixture
    $fixture.SelectedMemberIndices.AddRange([int[]]$initial)
    $fixture.HighlightedIndices.AddRange([int[]]@(0,1,2,3))
    [void][SelectionFixture]::Select($fixture, $slot, $index, $reject)
    if (($fixture.SelectedMemberIndices -join ',') -ne ($expected -join ',')) { throw 'Incorrect selected members.' }
    if (($fixture.HighlightedIndices -join ',') -ne ($highlights -join ',')) { throw 'Incorrect highlights.' }
    if ($fixture.RouteIsDirty -ne (-not $reject)) { throw 'Only accepted selections should invalidate route costs.' }
    $script:passed++
}
Check-Selection @(0,1,2,-1) 1 -1 $false @(0,-1,-1,-1) @(0,1,-1,-1)
Check-Selection @(0,1,2,3) 2 -1 $false @(0,1,-1,-1) @(0,1,2,-1)
Check-Selection @(0,1,2,3) 1 -1 $true @(0,1,2,3) @(0,1,2,3)
Check-Selection @(0,1,2,3) 1 4 $false @(0,4,2,3) @(0,1,2,3)
Check-Selection @(0,1,2,3) 0 -1 $true @(0,1,2,3) @(0,1,2,3)
$party = New-Object FourPersonPartyLogic
foreach ($slot in 0..3) {
    $party.ActiveSelectionSlot = $slot
    $forward = [FourPersonPartyLogic]::FindNextAvailableIndex(2, 3, $party, 1, $null)
    $back = [FourPersonPartyLogic]::FindNextAvailableIndex(0, 3, $party, -1, $null)
    if ($slot -eq 0) {
        if ($forward -ne 0 -or $back -ne 2) { throw 'Slot one must wrap between real travellers.' }
    } elseif ($forward -ne -1 -or $back -ne -1) { throw 'Optional slots must allow Nobody.' }
    $passed++
}
$eligible = [FamilyMember[]]@((New-Object FamilyMember), (New-Object FamilyMember), (New-Object FamilyMember), (New-Object FamilyMember))
$party.SelectedMemberIndices.AddRange([int[]]@(1,2,-1,-1))
if (!$party.CanDepart($eligible)) { throw 'Without a hook, mobile travellers can leave.' }
$passed++
$party.canConfirm = { param($members) $members.Contains($eligible[0]) }
if ($party.CanDepart($eligible)) { throw 'An unselected member must not satisfy the hook.' }
$passed++
$party.SelectedMemberIndices[3] = 0
$party.SelectedMemberIndices[2] = 3
if (!$party.CanDepart($eligible)) { throw 'Hook missed the fourth traveller.' }
$passed++
$eligible[1].Speed = 0
if ($party.CanDepart($eligible)) { throw 'A hook cannot override movement restrictions.' }
$passed++
$repair = Get-Content -Raw (Join-Path $root 'ExpeditionFour/SavePatches/PatchBrokenSaves.cs')
if ($repair -match 'AddMemberToParty|\.person\s*=|\.isAway\s*=') { throw 'Orphan reporting must not mutate membership or away flags.' }
if ($repair -notmatch 'party ownership is unknown') { throw 'Missing orphan diagnostic.' }
$passed++
Write-Output "PASS: $passed checks, 0 failed. Selection uses the extracted production transaction; orphan protection is a source contract."
