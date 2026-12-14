// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Steamworks;
using UnityEngine;

namespace PuckControl
{
    /// <summary>A course someone put on the Workshop.</summary>
    internal sealed class FoundCourse
    {
        public ulong Id, Owner;
        public uint Likes;
        public Course Course;

        /// <summary>The maker's Steam name; empty until Steam has fetched it.</summary>
        public string By
        {
            get
            {
                if (!SteamManager.IsInitialized) return "";
                string n = SteamFriends.GetFriendPersonaName(new CSteamID(Owner));
                return string.IsNullOrEmpty(n) || n == "[unknown]" ? "" : Course.Clean(n, 32);
            }
        }
    }

    /// <summary>
    /// Courses on Puck's Steam Workshop. A course is an ordinary Workshop item tagged "Course" whose whole layout sits
    /// in the item's metadata, so browsing needs no downloads and no subscriptions: one query brings 50 playable courses.
    /// Every call ends in the callback, with an error message you can show when it didn't work.
    /// </summary>
    internal static class CourseWorkshop
    {
        const string Tag = "Course";
        const string Agreement = "https://steamcommunity.com/sharedfiles/workshoplegalagreement";
        static readonly AppId_t App = new AppId_t(2994020);
        // Steam answers through these; one that's garbage collected never answers
        static readonly HashSet<CallResult<SteamUGCQueryCompleted_t>> queries = new HashSet<CallResult<SteamUGCQueryCompleted_t>>();
        static CallResult<CreateItemResult_t> createCall;
        static CallResult<SubmitItemUpdateResult_t> submitCall;
        static CallResult<SetUserItemVoteResult_t> voteCall;

        public static bool Uploading { get; private set; }
        static bool Ready => SteamManager.IsInitialized;

        // Timed courses set medal times. A pack carries a completion flag on each shot instead.
        internal static bool Shareable(Course c) =>
            c != null && c.Name.Length > 0 && c.Proven && (c.IsPack || c.Gold > 0);

        static FoundCourse Read(UGCQueryHandle_t q, uint i)
        {
            if (!SteamUGC.GetQueryUGCResult(q, i, out var d) || d.m_eResult != EResult.k_EResultOK || d.m_bBanned) return null;
            if (!SteamUGC.GetQueryUGCMetadata(q, i, out var code, 5000)) return null;
            var c = Course.FromCode(code);
            // anyone can tag an item: what isn't a course you could skate isn't listed
            if (!Shareable(c)) return null;
            var owner = new CSteamID(d.m_ulSteamIDOwner);
            SteamFriends.RequestUserInformation(owner, true);
            return new FoundCourse { Id = d.m_nPublishedFileId.m_PublishedFileId, Owner = d.m_ulSteamIDOwner, Likes = d.m_unVotesUp, Course = c };
        }

        static void Send(UGCQueryHandle_t q, Action<List<FoundCourse>, string> done)
        {
            SteamUGC.SetReturnMetadata(q, true);
            // Popular and New can both be loading. Cancelling one would leave its tab waiting forever.
            CallResult<SteamUGCQueryCompleted_t> call = null;
            call = CallResult<SteamUGCQueryCompleted_t>.Create((r, failed) =>
            {
                queries.Remove(call);
                var list = new List<FoundCourse>();
                bool ok = !failed && r.m_eResult == EResult.k_EResultOK;
                if (ok) for (uint i = 0; i < r.m_unNumResultsReturned; i++) if (Read(r.m_handle, i) is FoundCourse f) list.Add(f);
                SteamUGC.ReleaseQueryUGCRequest(q);
                done(list, ok ? null : "Steam didn't answer. Try again in a moment.");
            });
            var request = SteamUGC.SendQueryUGCRequest(q);
            if (request == SteamAPICall_t.Invalid)
            {
                SteamUGC.ReleaseQueryUGCRequest(q);
                done(new List<FoundCourse>(), "Steam couldn't start the search.");
                return;
            }
            queries.Add(call);
            call.Set(request);
        }

        /// <summary>One page of 50, best liked or newest first.</summary>
        public static void List(bool newest, uint page, Action<List<FoundCourse>, string> done)
        {
            if (!Ready) { done(new List<FoundCourse>(), "Steam isn't running, so there are no shared courses to show."); return; }
            var q = SteamUGC.CreateQueryAllUGCRequest(newest ? EUGCQuery.k_EUGCQuery_RankedByPublicationDate : EUGCQuery.k_EUGCQuery_RankedByVote,
                EUGCMatchingUGCType.k_EUGCMatchingUGCType_Items_ReadyToUse, App, App, page);
            SteamUGC.AddRequiredTag(q, Tag);
            Send(q, done);
        }

        public static void Find(ulong id, Action<FoundCourse, string> done)
        {
            if (!Ready) { done(null, "Steam isn't running."); return; }
            var q = SteamUGC.CreateQueryUGCDetailsRequest(new[] { new PublishedFileId_t(id) }, 1);
            Send(q, (l, error) => done(l.FirstOrDefault(), error ?? (l.Count == 0 ? "That course isn't on the Workshop any more." : null)));
        }

        public static void Like(ulong id, Action<string> done)
        {
            if (!Ready) { done("Steam isn't running."); return; }
            voteCall = CallResult<SetUserItemVoteResult_t>.Create((r, failed) =>
                done(!failed && r.m_eResult == EResult.k_EResultOK ? null : "Steam didn't take the like. Try again."));
            voteCall.Set(SteamUGC.SetUserItemVote(new PublishedFileId_t(id), true));
        }

        /// <summary>Puts a course up, or updates it where it is. Only ever called by the Publish button. `done` gets the
        /// item's number and, if something went wrong, what.</summary>
        public static void Publish(Course c, ulong id, Texture2D picture, Action<ulong, string> done)
        {
            string code = c.ToCode();
            if (!Ready) { done(id, "Steam isn't running."); return; }
            if (Uploading) { done(id, "Still publishing the last one."); return; }
            if (!Shareable(c)) { done(id, c.IsDrill ? "Clear every stage in Test all before publishing." : c.IsPack ? "Score every shot before publishing." : "Finish the course once before publishing."); return; }
            if (code.Length > Course.MaxCode) { done(id, "This course is too big to share. Take some pieces out."); return; }
            Uploading = true;
            string dir = Path.Combine(Application.temporaryCachePath, "PuckControl_course"), shot = null;
            void End(ulong at, string error)
            {
                Uploading = false;
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (IOException) { }
                done(at, error);
            }
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.CreateDirectory(Path.Combine(dir, "content"));
                File.WriteAllText(Path.Combine(dir, "content", "course.txt"), code);
                if (picture) { shot = Path.Combine(dir, "preview.jpg"); File.WriteAllBytes(shot, picture.EncodeToJPG(88)); }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { End(id, "Couldn't write the course to upload: " + e.Message); return; }

            if (id != 0) { Submit(id); return; }
            createCall = CallResult<CreateItemResult_t>.Create((r, failed) =>
            {
                if (failed || r.m_eResult != EResult.k_EResultOK) { End(0, "Steam said no: " + Reason(failed ? EResult.k_EResultFail : r.m_eResult)); return; }
                Submit(r.m_nPublishedFileId.m_PublishedFileId);
            });
            createCall.Set(SteamUGC.CreateItem(App, EWorkshopFileType.k_EWorkshopFileTypeCommunity));

            void Submit(ulong at)
            {
                var h = SteamUGC.StartItemUpdate(App, new PublishedFileId_t(at));
                bool ok = SteamUGC.SetItemTitle(h, c.Name)
                    && SteamUGC.SetItemDescription(h, (c.Tip.Length > 0 ? c.Tip + "\n\n" : "") +
                        $"A {(c.IsDrill ? "drill" : c.IsPack ? "shot pack" : "course")} for {Pack.Title}. Nothing to subscribe to: in Puck, open {Pack.Title} (F6), go to Courses and paste this code:\n{Courses.ShortCode(at)}\n\nGet {Pack.Title}: {Pack.WorkshopUrl}")
                    && SteamUGC.SetItemMetadata(h, code)
                    && SteamUGC.SetItemTags(h, new List<string> { Tag })
                    && SteamUGC.SetItemContent(h, Path.Combine(dir, "content"))
                    && (shot == null || SteamUGC.SetItemPreview(h, shot))
                    && SteamUGC.SetItemVisibility(h, ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPublic);
                if (!ok) { End(at, "Steam didn't accept the course."); return; }
                submitCall = CallResult<SubmitItemUpdateResult_t>.Create((r, failed) =>
                {
                    if (failed || r.m_eResult != EResult.k_EResultOK) { End(at, "Steam said no: " + Reason(failed ? EResult.k_EResultFail : r.m_eResult)); return; }
                    // without the agreement the item exists but nobody else can see it
                    if (r.m_bUserNeedsToAcceptWorkshopLegalAgreement) SteamFriends.ActivateGameOverlayToWebPage(Agreement);
                    End(at, null);
                });
                submitCall.Set(SteamUGC.SubmitItemUpdate(h, "Course updated"));
            }
        }

        static string Reason(EResult r) =>
            r == EResult.k_EResultInsufficientPrivilege ? "your account can't post on the Workshop." :
            r == EResult.k_EResultNotLoggedOn ? "you're not signed in." :
            r == EResult.k_EResultTimeout || r == EResult.k_EResultNoConnection ? "no connection." :
            r == EResult.k_EResultLimitExceeded ? "your Steam Cloud space for Puck is full." :
            r == EResult.k_EResultFileNotFound ? "the item is gone from the Workshop." : r.ToString().Replace("k_EResult", "") + ".";

        public static void OpenAgreement() => Open(Agreement);
        static void Open(string url)
        {
            if (Ready && SteamUtils.IsOverlayEnabled()) SteamFriends.ActivateGameOverlayToWebPage(url);
            else Application.OpenURL(url);
        }
    }
}
