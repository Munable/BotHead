namespace BotHead;

// An advisory reservation spans native clients on this PC. Online resources
// also coordinate through the selected private share, without sharing secrets.
internal sealed record Slot(string Id, string Route, string Key, string Request, long Until, string? Room,
    string? Mark, long Created)
{
    internal bool Alive => Until > Now && Until <= Now + 8 * 3600_000L + 120_000;
}
internal sealed record Hold(string Owner, string Proof, long Until);

internal static class ResourceSlots
{
    internal static bool Busy(ResourceBook b, string key) => b.Slots.Any(s => s.Key == key && s.Alive);
    static string SharedPath(StudioFolder f, string key) =>
        Path.Combine(f.Sub("reservations"), Hash(Utf(f.Room + "/" + key)) + ".json");
    static Hold? ReadMark(string path, bool creating = false)
    {
        StudioFolder.Plain(path);
        try
        {
            // SMB can cache both positive and negative directory lookups.
            // Open the record itself; an owner always opens with write access.
            using var f = new FileStream(path, creating ? FileMode.OpenOrCreate : FileMode.Open,
                creating ? FileAccess.ReadWrite : FileAccess.Read, creating ? FileShare.None : FileShare.Read, 4096, FileOptions.None);
            if (f.Length == 0) return null;
            Require(f.Length < 4096, "共享预约记录异常。");
            var mark = JsonSerializer.Deserialize<Hold>(f,Json) ?? throw new InvalidDataException();
            Require(mark.Until < Now + 9 * 3600_000L, "共享预约时间异常，请核对两机时钟。");
            return mark.Until > Now ? mark : null;
        }
        catch (FileNotFoundException) when (!creating) { return null; }
    }
    static void Store(string path, Hold hold)
    {
        using var w = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite,
            FileShare.None, 4096, FileOptions.WriteThrough);
        JsonSerializer.Serialize(w,hold,Json);
        w.SetLength(w.Position);
        w.Flush(true);
    }
    internal static bool OtherComputer(StudioFolder f, ResourceItem item)
        => ResourceBook.IsUltra(item) && ReadMark(SharedPath(f, item.Key)) is Hold h && h.Owner != f.Member;
    internal static ResourceItem Resolve(ResourceBook book, string route)
        => book.All.FirstOrDefault(s => book.Enabled(s) && route.Length == 32 && book.Rule(s).Revision == route)
            ?? throw new InvalidOperationException("入口已失效，请重新查询。");
    internal static Slot Reserve(ResourceVault vault, string route, string request, int minutes, MachineMeters meter,bool station=false)
    {
        Require(Regex.IsMatch(request, @"\A[A-Za-z0-9_-]{8,64}\z") && minutes is >= 1 and <= 480,
            "请提供稳定请求编号和 1 到 480 分钟的时长。");
        var book = vault.Read();
        var item = Resolve(book, route);
        bool paired = !station && ResourceBook.IsUltra(item) && book.Folder != null;
        StudioFolder? folder = paired ? book.Folder : null;
        folder?.Verify();
        using var gate = folder?.Lock("reserve");
        var path = folder == null ? null : SharedPath(folder, item.Key);
        var shared = path == null ? null : ReadMark(path, true);
        var present = book.Slots.FirstOrDefault(r => r.Request == request && r.Alive);
        if (present != null)
        {
            Require(present.Route == route && present.Room == folder?.Room &&
                (folder == null || shared?.Proof == present.Mark), "请求编号已在使用或预约已失效。");
            return present;
        }
        Require(shared == null, "该资源已被其他线程预约。");
        var id = Id();
        var slot = new Slot(id, route, item.Key, request, Now + minutes * 60000L, folder?.Room,
            folder == null ? null : Hash(Utf(id)), Now);
        if (path != null) Store(path, new Hold(folder!.Member, slot.Mark!, slot.Until));
        try
        {
            return vault.Access(b =>
            {
                Require(b.Folder == book.Folder && Resolve(b, route).Key == item.Key, "设置已变化，请重新查询。");
                b.Slots.RemoveAll(x => !x.Alive);
                var replay = b.Slots.FirstOrDefault(r => r.Request == request);
                if (replay != null)
                {
                    Require(replay.Route == route, "已有同号预约。");
                    return replay;
                }
                Require(!b.Occupied(item) && b.Slots.Count < 56, "该资源已有任务，暂缓使用。");
                Require(item.Key != "workstation" || meter.Fresh && !meter.Heavy, "当前算力忙碌或状态未知。");
                Require(item.Key != "drive-c" || meter.Fresh && meter.DiskFree > 0, "磁盘状态未知或空间不足。");
                Require(b.Rule(item).Left != 0 && vault.Current(b,item.Key)?.Depleted != true,
                    "资源余额不足。");
                b.Slots.Add(slot);
                return slot;
            }, true);
        }
        catch
        {
            if (path != null && ReadMark(path,true)?.Proof == slot.Mark) Store(path, new Hold("","",0));
            throw;
        }
    }
    internal static bool Release(ResourceVault vault, string id)
    {
        var book = vault.Read();
        var selected = book.Slots.FirstOrDefault(s => s.Id == id);
        if (selected == null) return false;
        if (selected.Room != null && selected.Alive && book.Folder is StudioFolder room && room.Room == selected.Room)
        {
            room.Verify();
            using var gate = room.Lock("reserve");
            var path = SharedPath(room, selected.Key);
            if (ReadMark(path,true)?.Proof == selected.Mark) Store(path,new Hold("","",0));
        }
        vault.Change(b => b.Slots.RemoveAll(s => s.Id == id));
        return true;
    }
}
