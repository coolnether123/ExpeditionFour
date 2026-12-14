using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using HarmonyLib;
using ModAPI.Reflection;
using FourPersonExpeditions;

namespace FourPersonExpeditions
{
    /// <summary>
    /// Core logic controller for the four-person expedition mod.
    /// Manages the state for party selection, loadouts, and map paging.
    /// This component is typically attached to the ExpeditionMainPanelNew GameObject.
    /// </summary>
    public class FourPersonPartyLogic : MonoBehaviour
    {
        // --- Configuration ---
        public int MaxPartySize = 4;

        // --- Expedition Setup State ---
        public List<int> SelectedMemberIndices = new List<int>();
        public List<int> HighlightedIndices = new List<int>();
        private System.Func<IList<FamilyMember>, bool> canConfirm;
        private readonly List<FamilyMember> selectedParty = new List<FamilyMember>(4);

        public void BindPartyRules()
        {
            var type = AccessTools.TypeByName("Lifespan.ChildCapabilityPatches");
            var method = type?.GetMethod("CanConfirmExpedition", new[] { typeof(IList<FamilyMember>) });
            canConfirm = method == null ? null : (System.Func<IList<FamilyMember>, bool>)
                System.Delegate.CreateDelegate(typeof(System.Func<IList<FamilyMember>, bool>), method);
        }

        public bool CanDepart(IList<FamilyMember> eligible)
        {
            selectedParty.Clear();
            if (eligible == null || SelectedMemberIndices.Count == 0 || SelectedMemberIndices[0] < 0) return false;
            foreach (int index in SelectedMemberIndices)
            {
                if (index == -1) continue;
                if (index < 0 || index >= eligible.Count) return false;
                var member = eligible[index];
                if (member == null || member.GetWalkSpeed() <= 0f) return false;
                selectedParty.Add(member);
            }
            return canConfirm == null || canConfirm(selectedParty);
        }

        public int ActiveSelectionSlot = 0;
        public int ActiveLoadoutIndex = -1;
        public bool isInitialized = false;

        // --- Map Panel State ---
        public int mapScreenPage = 0;
        public bool isMapUIInitialized = false; 
        public GameObject pageLeftArrow;
        public GameObject pageRightArrow;
        public UILabel pageIndicatorLabel;

        // --- Object References ---
        public List<PartyMember> AllPartyMembers = new List<PartyMember>();
        public List<ExpeditionPartySetup.MemberAvatar> AllMemberAvatars = new List<ExpeditionPartySetup.MemberAvatar>();
        public Vector3 AvatarStepOffset = Vector3.zero;

        public void Awake()
        {
            // Initialize party size from config
            MaxPartySize = Mathf.Max(2, FourPersonConfig.MaxPartySize);
            EnsureStateListsSize();
        }

        /// <summary>
        /// Resets the internal selection state.
        /// </summary>
        public void ResetState()
        {
            selectedParty.Clear();
            ActiveSelectionSlot = 0;
            ActiveLoadoutIndex = -1;
            mapScreenPage = 0; 
            EnsureStateListsSize();
            for (int i = 0; i < MaxPartySize; i++)
            {
                SelectedMemberIndices[i] = -1;
                HighlightedIndices[i] = -1;
            }
        }

        /// <summary>
        /// Checks if a character is already selected in another slot.
        /// </summary>
        public bool IsIndexSelected(int characterIndex)
        {
            if (characterIndex == -1) return false;
            for (int i = 0; i < this.SelectedMemberIndices.Count; i++)
            {
                if (i == this.ActiveSelectionSlot) continue;
                if (this.SelectedMemberIndices[i] == characterIndex) return true;
            }
            return false;
        }

        /// <summary>
        /// Maintains state list sizes consistent with MaxPartySize.
        /// </summary>
        private void EnsureStateListsSize()
        {
            MaxPartySize = Mathf.Max(2, MaxPartySize);
            while (SelectedMemberIndices.Count < MaxPartySize) SelectedMemberIndices.Add(-1);
            while (HighlightedIndices.Count < MaxPartySize) HighlightedIndices.Add(-1);
            while (SelectedMemberIndices.Count > MaxPartySize) SelectedMemberIndices.RemoveAt(SelectedMemberIndices.Count - 1);
            while (HighlightedIndices.Count > MaxPartySize) HighlightedIndices.RemoveAt(HighlightedIndices.Count - 1);
        }

        /// <summary>
        /// Restores the active selector slot to the configured range before UI code indexes state lists.
        /// </summary>
        public int NormalizeActiveSelectionSlot()
        {
            EnsureStateListsSize();

            int normalizedSlot = Mathf.Clamp(ActiveSelectionSlot, 0, MaxPartySize - 1);
            if (normalizedSlot != ActiveSelectionSlot)
            {
                FPELog.Warn($"[FPE] Selector slot {ActiveSelectionSlot} was outside 0..{MaxPartySize - 1}; refreshing slot {normalizedSlot}.");
                ActiveSelectionSlot = normalizedSlot;
            }

            return normalizedSlot;
        }

        // --- Paging logic for the Map screen ---

        /// <summary>
        /// Advances to the next page of members on the map summary.
        /// </summary>
        public void NextMapPage()
        {
            try
            {
                FPELog.Debug("NextMapPage clicked.");
                
                var panel = GetComponent<PartyMapPanel>();
                if (panel == null) panel = Object.FindObjectOfType<PartyMapPanel>();
                
                if (panel == null)
                {
                    FPELog.Error("NextMapPage: PartyMapPanel not found.");
                    return;
                }
                
                List<ExplorationParty> allParties = null;
                if (Safe.TryGetField(panel, "m_allParties", out object partiesObj)) allParties = partiesObj as List<ExplorationParty>;
                
                int currentIndex = 0;
                Safe.TryGetField(panel, "m_currentPartyIndex", out currentIndex);

                if (allParties == null || currentIndex < 0 || currentIndex >= allParties.Count || allParties[currentIndex] == null)
                {
                    FPELog.Warn($"NextMapPage: Invalid party state at index {currentIndex}");
                    return;
                }

                int memberCount = allParties[currentIndex].membersCount;
                int maxPages = Mathf.Max(1, Mathf.CeilToInt(memberCount / 2.0f));

                if (mapScreenPage < maxPages - 1)
                {
                    mapScreenPage++;
                    FPELog.Debug($"NextMapPage advancing to page {mapScreenPage}.");
                    StartCoroutine(DelayedUpdateUI(panel));
                }
            }
            catch (System.Exception ex)
            {
                FPELog.Error($"NextMapPage Exception: {ex}");
            }
        }

        /// <summary>
        /// Returns to the previous page of members on the map summary.
        /// </summary>
        public void PreviousMapPage()
        {
            try
            {
                FPELog.Debug("PreviousMapPage clicked.");
                
                var panel = GetComponent<PartyMapPanel>();
                if (panel == null) panel = Object.FindObjectOfType<PartyMapPanel>();
                
                if (panel == null) return;

                if (mapScreenPage > 0)
                {
                    mapScreenPage--;
                    FPELog.Debug($"PreviousMapPage returning to page {mapScreenPage}.");
                    StartCoroutine(DelayedUpdateUI(panel));
                }
            }
            catch (System.Exception ex)
            {
                FPELog.Error($"PreviousMapPage Exception: {ex}");
            }
        }

        private IEnumerator DelayedUpdateUI(PartyMapPanel panel)
        {
            // Delay for one frame. This breaks the NGUI event processing chain
            // preventing Access Violations during the click dispatcher.
            yield return null; 
            
            if (panel == null) yield break;
            
            FPELog.Debug("DelayedUpdateUI triggering UpdateUI.");
            Safe.InvokeMethod(panel, "UpdateUI");
        }
    }

    /// <summary>
    /// Global configuration constants for the mod.
    /// </summary>
    public static class FourPersonConfig
    {
        public const int MaxPartySize = 4;
    }
}
