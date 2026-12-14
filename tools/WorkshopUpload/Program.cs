// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
// Publishes workshop/item.json to Puck's Steam Workshop through the Steamworks API.
// It signs in as whoever is logged into the running Steam client (no password), and unlike SteamCMD's
// workshop_build_item it can set tags and add gallery images.
//
//   dotnet run -- <item.json> --dry-run   sign in, check every file, upload nothing
//   dotnet run -- <item.json>             create the item (first time) or update it
//   dotnet run -- <item.json> --replace-gallery   also remove the item's gallery images and upload the current set
//   ... --images-only --note="..."   leave the mod files alone (no update for subscribers); --note overrides changeNote
using System.Text.Json;
using System.Text.Json.Nodes;
using Steamworks;

static class Program
{
    const uint PuckAppId = 2994020;

    static int Main(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("usage: WorkshopUpload <item.json> [--dry-run]"); return 64; }
        string itemPath = Path.GetFullPath(args[0]);
        bool dryRun = args.Contains("--dry-run");
        bool noGallery = args.Contains("--no-gallery");   // upload text, tags, content and the main image only
        bool replaceGallery = args.Contains("--replace-gallery");
        bool imagesOnly = args.Contains("--images-only");
        string baseDir = Path.GetDirectoryName(itemPath);
        var item = JsonNode.Parse(File.ReadAllText(itemPath)).AsObject();
        string P(string key) => Path.GetFullPath(Path.Combine(baseDir, (string)item[key]));

        // ---- check everything before touching Steam
        var problems = new List<string>();
        string content = P("contentFolder"), preview = P("preview"), descriptionFile = P("descriptionFile");
        if (!Directory.Exists(content)) problems.Add($"content folder missing: {content}");
        else
        {
            var dlls = Directory.GetFiles(content, "*.dll", SearchOption.AllDirectories);
            if (dlls.Length != 1 || !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(Path.GetDirectoryName(dlls[0])), @"^B\d+$"))
                problems.Add("content must hold exactly one .dll, in a folder named after Puck's build (B1572)");
        }
        CheckImage(preview, problems);
        if (!File.Exists(descriptionFile)) problems.Add($"description missing: {descriptionFile}");
        var gallery = (item["gallery"]?.AsArray() ?? new JsonArray()).Select(n => Path.GetFullPath(Path.Combine(baseDir, (string)n))).ToList();
        foreach (var g in gallery) CheckImage(g, problems);
        string description = File.Exists(descriptionFile) ? File.ReadAllText(descriptionFile) : "";
        if (description.Length > 8000) problems.Add($"description is {description.Length} chars, Steam's limit is 8000");
        string title = (string)item["title"];
        if (string.IsNullOrWhiteSpace(title) || title.Length > 128) problems.Add("title must be 1-128 chars");
        var tags = (item["tags"]?.AsArray() ?? new JsonArray()).Select(n => (string)n).ToList();
        string visibility = (string)item["visibility"] ?? "private";
        ulong publishedId = ulong.TryParse((string)item["publishedFileId"] ?? "", out var id) ? id : 0;
        bool galleryDone = !replaceGallery && ((bool?)item["galleryUploaded"] ?? false);

        Console.WriteLine($"title       {title}");
        Console.WriteLine($"item        {(publishedId == 0 ? "NEW (will be created)" : publishedId.ToString())}");
        Console.WriteLine($"visibility  {visibility}");
        Console.WriteLine($"tags        {string.Join(", ", tags)}");
        Console.WriteLine($"content     {(imagesOnly ? "unchanged (--images-only) " : "")}{content} ({string.Join(", ", Directory.Exists(content) ? Directory.GetFiles(content, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(content, f)) : Array.Empty<string>())})");
        Console.WriteLine($"preview     {preview}");
        Console.WriteLine($"gallery     {gallery.Count} image(s){(galleryDone ? " - already uploaded, skipped" : "")}");
        Console.WriteLine($"description {description.Length} chars");
        if (problems.Count > 0) { foreach (var p in problems) Console.Error.WriteLine("problem: " + p); return 1; }

        // ---- Steam
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "steam_appid.txt"), PuckAppId.ToString());
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        if (!SteamAPI.Init()) { Console.Error.WriteLine("Steam API init failed: is Steam running and logged in, and do you own Puck?"); return 2; }
        try
        {
            Console.WriteLine($"steam user  {SteamFriends.GetPersonaName()} ({SteamUser.GetSteamID()})");
            // Workshop images count against the account's Steam Cloud quota for the game; too little -> LimitExceeded
            if (SteamRemoteStorage.GetQuota(out ulong quotaTotal, out ulong quotaFree))
                Console.WriteLine($"cloud quota {quotaFree / 1024} KB free of {quotaTotal / 1024} KB");
            // Check the images fit before creating/updating anything: a half-finished upload leaves orphan files
            // in the cloud and an empty item behind.
            long need = new FileInfo(preview).Length + (galleryDone || noGallery ? 0 : gallery.Sum(g => new FileInfo(g).Length));
            if (SteamRemoteStorage.GetQuota(out ulong _, out ulong freeNow) && (ulong)need > freeNow)
            {
                Console.Error.WriteLine($"images need {need / 1024} KB but only {freeNow / 1024} KB of Steam Cloud is free for Puck; shrink them or upload with --no-gallery");
                return 1;
            }
            Console.WriteLine($"images      {need / 1024} KB, fits");
            if (dryRun) { Console.WriteLine("dry run: everything checks out, nothing uploaded."); return 0; }

            if (publishedId == 0)
            {
                var created = Wait<CreateItemResult_t>(SteamUGC.CreateItem(new AppId_t(PuckAppId), EWorkshopFileType.k_EWorkshopFileTypeCommunity));
                if (created.m_bUserNeedsToAcceptWorkshopLegalAgreement)
                    Console.Error.WriteLine("note: accept the Workshop agreement at https://steamcommunity.com/workshop/workshoplegalagreement/ or the item stays hidden");
                if (created.m_eResult != EResult.k_EResultOK) { Console.Error.WriteLine($"create failed: {created.m_eResult}"); return 1; }
                publishedId = created.m_nPublishedFileId.m_PublishedFileId;
                item["publishedFileId"] = publishedId.ToString();
                Save(itemPath, item);   // save right away so a failed upload can't orphan a second item
                Console.WriteLine($"created item {publishedId}");
            }

            uint oldPreviews = 0;
            if (replaceGallery && publishedId != 0)
            {
                var q = SteamUGC.CreateQueryUGCDetailsRequest(new[] { new PublishedFileId_t(publishedId) }, 1);
                SteamUGC.SetReturnAdditionalPreviews(q, true);
                var qr = Wait<SteamUGCQueryCompleted_t>(SteamUGC.SendQueryUGCRequest(q));
                if (qr.m_eResult != EResult.k_EResultOK) { Console.Error.WriteLine($"gallery query failed: {qr.m_eResult}"); SteamUGC.ReleaseQueryUGCRequest(q); return 1; }
                oldPreviews = SteamUGC.GetQueryUGCNumAdditionalPreviews(q, 0);
                SteamUGC.ReleaseQueryUGCRequest(q);
                Console.WriteLine($"gallery     replacing {oldPreviews} old image(s)");
            }

            var h = SteamUGC.StartItemUpdate(new AppId_t(PuckAppId), new PublishedFileId_t(publishedId));
            for (uint i = oldPreviews; i-- > 0;) SteamUGC.RemoveItemPreview(h, i);   // highest index first
            SteamUGC.SetItemTitle(h, title);
            SteamUGC.SetItemDescription(h, description);
            SteamUGC.SetItemTags(h, tags);
            SteamUGC.SetItemVisibility(h, visibility switch
            {
                "public" => ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPublic,
                "friends" => ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityFriendsOnly,
                "unlisted" => ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityUnlisted,
                _ => ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPrivate,
            });
            if (!imagesOnly) SteamUGC.SetItemContent(h, content);
            SteamUGC.SetItemPreview(h, preview);
            if (!galleryDone && !noGallery) foreach (var g in gallery) SteamUGC.AddItemPreviewFile(h, g, EItemPreviewType.k_EItemPreviewType_Image);

            var call = SteamUGC.SubmitItemUpdate(h, args.FirstOrDefault(a => a.StartsWith("--note="))?.Substring(7) ?? (string)item["changeNote"] ?? "");
            var result = Wait<SubmitItemUpdateResult_t>(call, () =>
            {
                var st = SteamUGC.GetItemUpdateProgress(h, out ulong done, out ulong total);
                return total > 0 ? $"{st} {done * 100 / total}%" : st.ToString();
            });
            if (result.m_eResult != EResult.k_EResultOK) { Console.Error.WriteLine($"upload failed: {result.m_eResult}"); return 1; }
            if (!galleryDone && !noGallery && gallery.Count > 0) { item["galleryUploaded"] = true; Save(itemPath, item); }
            Console.WriteLine($"done: https://steamcommunity.com/sharedfiles/filedetails/?id={publishedId}");
            return 0;
        }
        finally { SteamAPI.Shutdown(); }
    }

    static void CheckImage(string path, List<string> problems)
    {
        if (!File.Exists(path)) { problems.Add($"image missing: {path}"); return; }
        long size = new FileInfo(path).Length;
        if (size > 1024 * 1024) problems.Add($"{Path.GetFileName(path)} is {size / 1024} KB; Steam previews must be under 1 MB");
    }

    static void Save(string path, JsonObject item) =>
        File.WriteAllText(path, item.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");

    static T Wait<T>(SteamAPICall_t call, Func<string> progress = null) where T : struct
    {
        T? result = null; bool failed = false;
        var cr = CallResult<T>.Create((r, ioFailure) => { result = r; failed = ioFailure; });
        cr.Set(call);
        string last = null;
        var deadline = DateTime.UtcNow.AddMinutes(10);
        while (result == null && DateTime.UtcNow < deadline)
        {
            SteamAPI.RunCallbacks();
            string p = progress?.Invoke();
            if (p != null && p != last) { Console.WriteLine("  " + p); last = p; }
            Thread.Sleep(100);
        }
        if (result == null || failed) throw new Exception($"Steam call {typeof(T).Name} {(failed ? "failed (IO)" : "timed out")}");
        return result.Value;
    }
}
