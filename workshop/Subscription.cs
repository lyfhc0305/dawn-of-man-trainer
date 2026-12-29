using System;
using System.IO;
using System.Security.Cryptography;
using Steamworks;
using UnityEngine;

namespace DawnTrainer
{
    public sealed partial class Trainer
    {
        internal const string WorkshopRevision = "工坊 W5";
        private static bool workshopEnabled, restartRequired;
        private static string WorkshopVersion()
        {
            return Version + " · " + Lang.Pick(WorkshopRevision, "Workshop W5") +
                (restartRequired ? Lang.Pick(" · 重启更新", " · Restart") : "");
        }
        private static CallResult<SteamUGCRequestUGCDetailsResult_t> updateCheck;
        private static Callback<DownloadItemResult_t> download;

        private static void RequestUpdate(PublishedFileId_t item)
        {
            // Steam owns all writes. Keep the current in-memory version for the entire session.
            uint state = SteamUGC.GetItemState(item);
            if ((state & 1) == 0 || (state & (16 | 32)) != 0) return;
            if (download == null)
                download = Callback<DownloadItemResult_t>.Create(delegate(DownloadItemResult_t result)
                {
                    if (result.m_nPublishedFileId != item || result.m_unAppID != new AppId_t(858810)) return;
                    Debug.Log("[DawnTrainer] Steam download: " + result.m_eResult);
                    if (instance == null) return;
                    if (result.m_eResult == EResult.k_EResultOK)
                    {
                        instance.Notify(Lang.Pick("工坊更新已下载，重启游戏后生效", "Workshop update downloaded. Restart to apply."));
                        restartRequired = true;
                        if (instance.ui != null) instance.ui.Version = WorkshopVersion();
                    }
                    else instance.Notify(Lang.Pick("工坊下载未完成，当前版本继续运行", "Download incomplete. Keeping the current version."));
                });
            Debug.Log("[DawnTrainer] Steam background update requested: " + SteamUGC.DownloadItem(item, false));
        }

        private static void CheckUpdate(PublishedFileId_t item, uint installed)
        {
            if (!SteamUser.BLoggedOn()) return;
            updateCheck = CallResult<SteamUGCRequestUGCDetailsResult_t>.Create(delegate(SteamUGCRequestUGCDetailsResult_t response, bool failed)
            {
                try
                {
                    var info = response.m_details;
                    if (failed || info.m_eResult != EResult.k_EResultOK || info.m_nPublishedFileId != item ||
                        info.m_nConsumerAppID != new AppId_t(858810)) return;
                    Debug.Log("[DawnTrainer] Workshop timestamps installed=" + installed + " available=" + info.m_rtimeUpdated);
                    if (info.m_rtimeUpdated > installed) RequestUpdate(item);
                }
                catch (Exception ex) { Debug.LogWarning("[DawnTrainer] Update check: " + ex.Message); }
            });
            updateCheck.Set(SteamUGC.RequestUGCDetails(item, 0));
        }

        // Called at the end of the game's own Steam Workshop initialization.
        // Never initialize or shut down Steam on behalf of the game.
        public static void ConfirmWorkshop(ulong id, string path, string digest)
        {
            if (workshopEnabled) return;
            try
            {
                var item = new PublishedFileId_t(id);
                ulong size; string installed; uint time;
                uint state = SteamUGC.GetItemState(item);
                if ((state & 8) != 0) RequestUpdate(item);
                if ((state & 61) != 5 || !SteamUGC.GetItemInstallInfo(item, out size, out installed, 4096, out time)
                    || !WorkshopState.Ready(state, installed, path, digest))
                {
                    Debug.LogWarning("[DawnTrainer] Subscription not ready (state " + state + "). Wait for Steam and restart before loading modified saves.");
                    return;
                }
                workshopEnabled = true;
                Debug.Log("[DawnTrainer] Steam Workshop " + id + " verified / " + Version + " " + WorkshopRevision);
                try { CheckUpdate(item, time); }
                catch (Exception e) { Debug.LogWarning("[DawnTrainer] Offline update check: " + e.Message); }
            }
            catch (Exception e) { Debug.LogError("[DawnTrainer] Workshop disabled: " + e); }
        }
    }

    internal static class WorkshopState
    {
        internal static bool Ready(uint state, string installed, string path, string digest)
        {
            // Subscribed + Installed, no pending or in-progress replacement.
            if ((state & 5) != 5 || (state & (8 | 16 | 32)) != 0 || String.IsNullOrEmpty(installed)) return false;
            string file = Path.GetFullPath(Path.Combine(installed, "DawnTrainer.dom"));
            if (!String.Equals(file, path, StringComparison.OrdinalIgnoreCase)) return false;
            using (var stream = File.OpenRead(file))
            using (var sha = SHA256.Create())
                return stream.Length <= 8388608 && BitConverter.ToString(sha.ComputeHash(stream)) == digest;
        }
    }
}
