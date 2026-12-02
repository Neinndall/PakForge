using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PakForge.Services;

public static class WwiseEventResolver
{
    /// <summary>
    /// Standard Audiokinetic Wwise 32-bit FNV-1 hash (lowercase ASCII).
    /// </summary>
    public static uint ComputeFnv1Hash(string name)
    {
        if (string.IsNullOrEmpty(name)) return 0;
        uint hash = 2166136261u;
        foreach (char ch in name)
        {
            byte b = (byte)(ch is >= 'A' and <= 'Z' ? ch + 32 : ch);
            hash *= 16777619u;
            hash ^= b;
        }
        return hash;
    }

    /// <summary>
    /// Builds a hash -> human-readable name lookup from all mounted virtual file names
    /// (focusing on Wwise / Audio .uasset names, zero disk I/O).
    /// </summary>
    public static Dictionary<uint, string> BuildEventHashLookup(IEnumerable<string> virtualPaths)
    {
        var map = new Dictionary<uint, string>();
        foreach (var path in virtualPaths)
        {
            if (!path.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase))
                continue;

            // Prioritize Wwise/Audio folders, but also allow any AudioEvent_* asset
            bool isAudioPath = path.Contains("Wwise", StringComparison.OrdinalIgnoreCase)
                || path.Contains("Audio", StringComparison.OrdinalIgnoreCase)
                || path.Contains("Sound", StringComparison.OrdinalIgnoreCase)
                || path.Contains("Events", StringComparison.OrdinalIgnoreCase);

            var fileName = Path.GetFileNameWithoutExtension(path);
            if (string.IsNullOrEmpty(fileName)) continue;
            if (!isAudioPath && !fileName.Contains("AudioEvent", StringComparison.OrdinalIgnoreCase) && !fileName.StartsWith("Play_", StringComparison.OrdinalIgnoreCase))
                continue;

            var hash = ComputeFnv1Hash(fileName);
            map.TryAdd(hash, fileName);

            // Some UE/Wwise projects prefix assets with AE_ / Ak_ while the Wwise event omits it
            if (fileName.StartsWith("AE_", StringComparison.OrdinalIgnoreCase) && fileName.Length > 3)
                map.TryAdd(ComputeFnv1Hash(fileName[3..]), fileName);
        }

        return map;
    }

    /// <summary>
    /// Classifies an event or path into a concise audio category tag (VO, AMB, MUS, UI, SFX).
    /// </summary>
    public static string ClassifyCategory(string? eventName, string? fallbackPath = null)
    {
        var combined = $"{eventName} {fallbackPath}".ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(combined))
            return string.Empty;

        if (ContainsAny(combined, "_vo_", "vo_", "_vo", "voice", "dialog", "dialogue", "speech", "scream", "grunt", "breath", "laugh", "vocal", "narration", "announcer", "chatter"))
            return "VO";

        if (ContainsAny(combined, "_mus_", "mus_", "music", "chase", "terrorradius", "terror_radius", "theme", "lobby_music", "menu_music", "stinger", "soundtrack", "bgm", "ost"))
            return "MUS";

        if (ContainsAny(combined, "_amb_", "amb_", "ambience", "ambient", "wind", "rain", "thunder", "birds", "crickets", "roomtone", "environment", "weather", "fire_loop"))
            return "AMB";

        if (ContainsAny(combined, "_ui_", "ui_", "hud", "menu", "button", "click", "hover", "popup", "notification", "bloodweb", "store_"))
            return "UI";

        return "SFX";
    }

    private static bool ContainsAny(string text, params string[] tokens)
    {
        foreach (var t in tokens)
        {
            if (text.Contains(t, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Parses a Wwise .bnk HIRC chunk and resolves each embedded Media/Source ID (.wem)
    /// to the Event name(s) that trigger it, using the FNV-1 hash lookup.
    /// </summary>
    public static Dictionary<uint, string> MapBankMediaToEvents(
        byte[] bnkBytes,
        IReadOnlyDictionary<uint, string> eventHashLookup)
    {
        var result = new Dictionary<uint, string>();
        if (bnkBytes.Length < 16) return result;

        var eventsToActions = new Dictionary<uint, List<uint>>();
        var actionToTarget = new Dictionary<uint, uint>();
        var soundToMedia = new Dictionary<uint, List<uint>>();
        var objectToParent = new Dictionary<uint, uint>();
        var parentToChildren = new Dictionary<uint, List<uint>>();

        using var ms = new MemoryStream(bnkBytes, writable: false);
        using var br = new BinaryReader(ms);

        uint bkhdVersion = 135;

        while (ms.Position + 8 <= ms.Length)
        {
            var tag = Encoding.ASCII.GetString(br.ReadBytes(4));
            uint chunkSize = br.ReadUInt32();
            long chunkStart = ms.Position;
            if (chunkStart + chunkSize > ms.Length) break;

            if (tag == "BKHD" && chunkSize >= 4)
            {
                bkhdVersion = br.ReadUInt32();
            }
            else if (tag == "HIRC" && chunkSize >= 4)
            {
                uint itemCount = br.ReadUInt32();
                for (uint i = 0; i < itemCount && ms.Position + 5 <= chunkStart + chunkSize; i++)
                {
                    byte hircType = br.ReadByte();
                    uint itemSize = br.ReadUInt32();
                    long itemStart = ms.Position;
                    if (itemSize < 4 || itemStart + itemSize > chunkStart + chunkSize)
                        break;

                    uint objId = br.ReadUInt32();
                    long bodyStart = ms.Position;
                    long itemEnd = itemStart + itemSize;

                    try
                    {
                        switch (hircType)
                        {
                            case 2: // Sound SFX / Sound Voice
                                ParseSoundObject(br, bodyStart, itemEnd, bkhdVersion, objId, soundToMedia, objectToParent, parentToChildren);
                                break;
                            case 3: // Event Action
                                ParseActionObject(br, bodyStart, itemEnd, objId, actionToTarget);
                                break;
                            case 4: // Event
                                ParseEventObject(br, bodyStart, itemEnd, bkhdVersion, objId, eventsToActions);
                                break;
                            case 5: // Random/Sequence Container
                            case 6: // Switch Container
                            case 7: // Actor-Mixer
                            case 9: // Layer Container
                                ParseContainerParent(br, bodyStart, itemEnd, bkhdVersion, objId, objectToParent, parentToChildren);
                                break;
                            case 11: // Music Track
                                ParseMusicTrackObject(br, bodyStart, itemEnd, bkhdVersion, objId, soundToMedia, objectToParent, parentToChildren);
                                break;
                        }
                    }
                    catch
                    {
                        // Skip unrecognized HIRC object variant gracefully
                    }

                    ms.Position = itemEnd;
                }
            }

            ms.Position = chunkStart + chunkSize;
        }

        // Walk Event -> Action -> Target -> (descendants via parentToChildren) -> Sound -> MediaId
        foreach (var (eventId, actions) in eventsToActions)
        {
            if (!eventHashLookup.TryGetValue(eventId, out var eventName))
                eventName = $"Event_{eventId}";

            var visited = new HashSet<uint>();
            var queue = new Queue<uint>();

            foreach (var actId in actions)
            {
                if (actionToTarget.TryGetValue(actId, out var targetId) && visited.Add(targetId))
                    queue.Enqueue(targetId);
            }

            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();

                if (soundToMedia.TryGetValue(cur, out var mediaIds))
                {
                    foreach (var mediaId in mediaIds)
                    {
                        if (!result.ContainsKey(mediaId) || result[mediaId].StartsWith("Event_", StringComparison.Ordinal))
                            result[mediaId] = eventName;
                    }
                }

                if (parentToChildren.TryGetValue(cur, out var children))
                {
                    foreach (var child in children)
                    {
                        if (visited.Add(child))
                            queue.Enqueue(child);
                    }
                }
            }
        }

        return result;
    }

    private static void ParseEventObject(BinaryReader br, long bodyStart, long itemEnd, uint bkhdVersion, uint eventId, Dictionary<uint, List<uint>> eventsToActions)
    {
        br.BaseStream.Position = bodyStart;
        uint count = bkhdVersion <= 122 ? br.ReadUInt32() : ReadVarUint(br, itemEnd);
        if (count == 0 || count > 1024) return;

        var list = new List<uint>((int)count);
        for (uint i = 0; i < count && br.BaseStream.Position + 4 <= itemEnd; i++)
            list.Add(br.ReadUInt32());

        if (list.Count > 0)
            eventsToActions[eventId] = list;
    }

    private static void ParseActionObject(BinaryReader br, long bodyStart, long itemEnd, uint actionId, Dictionary<uint, uint> actionToTarget)
    {
        // Action: uint8 scope, uint8 actionType, uint32 referenceId (target object)
        if (bodyStart + 6 > itemEnd) return;
        br.BaseStream.Position = bodyStart;
        _ = br.ReadByte(); // scope
        byte actionType = br.ReadByte();
        uint targetId = br.ReadUInt32();
        // Play = 0x04, Trigger = 0x1E (or any positive target reference)
        if (targetId != 0 && (actionType == 0x04 || !actionToTarget.ContainsKey(actionId)))
            actionToTarget[actionId] = targetId;
    }

    private static void ParseSoundObject(
        BinaryReader br,
        long bodyStart,
        long itemEnd,
        uint bkhdVersion,
        uint objId,
        Dictionary<uint, List<uint>> soundToMedia,
        Dictionary<uint, uint> objectToParent,
        Dictionary<uint, List<uint>> parentToChildren)
    {
        // BankSourceData:
        // v150+: pluginId(4), streamType(1), sourceId(4), mediaId(4), inMemoryMediaSize(4), sourceBits(1) = 18 bytes
        // v89..149: pluginId(4), streamType(1), sourceId(4), inMemoryMediaSize(4), sourceBits(1) = 14 bytes
        int headerSize = bkhdVersion >= 150 ? 18 : 14;
        if (bodyStart + headerSize > itemEnd) return;
        br.BaseStream.Position = bodyStart;
        _ = br.ReadUInt32(); // pluginId
        byte streamType = br.ReadByte(); // 0=Data, 1=Prefetch, 2=Streaming
        if (streamType > 4) return;

        uint sourceId = br.ReadUInt32();
        uint mediaId = bkhdVersion >= 150 ? br.ReadUInt32() : sourceId;
        _ = br.ReadUInt32(); // inMemoryMediaSize
        _ = br.ReadByte();   // sourceBits

        if (!soundToMedia.TryGetValue(objId, out var list))
        {
            list = [];
            soundToMedia[objId] = list;
        }
        if (mediaId != 0) list.Add(mediaId);
        if (sourceId != 0 && sourceId != mediaId) list.Add(sourceId);

        TryReadNodeBaseParent(br, br.BaseStream.Position, itemEnd, bkhdVersion, objId, objectToParent, parentToChildren);
    }

    private static void ParseMusicTrackObject(
        BinaryReader br,
        long bodyStart,
        long itemEnd,
        uint bkhdVersion,
        uint objId,
        Dictionary<uint, List<uint>> soundToMedia,
        Dictionary<uint, uint> objectToParent,
        Dictionary<uint, List<uint>> parentToChildren)
    {
        if (bodyStart + 6 > itemEnd) return;
        br.BaseStream.Position = bodyStart;
        _ = br.ReadByte(); // flags
        uint numSources = br.ReadUInt32();
        if (numSources > 256) return;

        int srcSize = bkhdVersion >= 150 ? 18 : 14;
        for (uint i = 0; i < numSources && br.BaseStream.Position + srcSize <= itemEnd; i++)
        {
            _ = br.ReadUInt32(); // pluginId
            _ = br.ReadByte();   // streamType
            uint sourceId = br.ReadUInt32();
            uint mediaId = bkhdVersion >= 150 ? br.ReadUInt32() : sourceId;
            _ = br.ReadUInt32(); // inMemoryMediaSize
            _ = br.ReadByte();   // sourceBits

            if (!soundToMedia.TryGetValue(objId, out var list))
            {
                list = [];
                soundToMedia[objId] = list;
            }
            if (mediaId != 0) list.Add(mediaId);
            if (sourceId != 0 && sourceId != mediaId) list.Add(sourceId);
        }
    }

    private static void ParseContainerParent(
        BinaryReader br,
        long bodyStart,
        long itemEnd,
        uint bkhdVersion,
        uint objId,
        Dictionary<uint, uint> objectToParent,
        Dictionary<uint, List<uint>> parentToChildren)
    {
        TryReadNodeBaseParent(br, bodyStart, itemEnd, bkhdVersion, objId, objectToParent, parentToChildren);
    }

    private static void TryReadNodeBaseParent(
        BinaryReader br,
        long nodeBaseStart,
        long itemEnd,
        uint bkhdVersion,
        uint objId,
        Dictionary<uint, uint> objectToParent,
        Dictionary<uint, List<uint>> parentToChildren)
    {
        if (nodeBaseStart + 11 > itemEnd) return;
        br.BaseStream.Position = nodeBaseStart;
        _ = br.ReadByte(); // bIsOverrideParentFX
        byte numFx = br.ReadByte();
        if (numFx > 16) return;
        if (numFx > 0)
        {
            long skip = 1 + numFx * 7L;
            if (br.BaseStream.Position + skip > itemEnd) return;
            br.BaseStream.Position += skip;
        }

        // Wwise v145+ added NodeInitialMetadataParams (bIsOverrideParentMetadata + uNumFxMetadata)
        // and removed the separate bOverrideAttachmentParams byte before OverrideBusId in v150+
        if (bkhdVersion >= 145)
        {
            if (br.BaseStream.Position + 2 > itemEnd) return;
            _ = br.ReadByte(); // bIsOverrideParentMetadata
            byte numMeta = br.ReadByte();
            if (numMeta > 16) return;
            if (numMeta > 0)
            {
                long skip = numMeta * 5L;
                if (br.BaseStream.Position + skip > itemEnd) return;
                br.BaseStream.Position += skip;
            }
        }

        int beforeBus = bkhdVersion >= 150 ? 0 : 1;
        if (br.BaseStream.Position + beforeBus + 8 > itemEnd) return;
        if (beforeBus == 1) _ = br.ReadByte(); // bOverrideAttachmentParams (pre-v150)
        _ = br.ReadUInt32(); // OverrideBusId
        uint parentId = br.ReadUInt32();

        if (parentId != 0 && parentId != objId)
        {
            objectToParent[objId] = parentId;
            if (!parentToChildren.TryGetValue(parentId, out var children))
            {
                children = [];
                parentToChildren[parentId] = children;
            }
            children.Add(objId);
        }
    }

    private static uint ReadVarUint(BinaryReader br, long limit)
    {
        uint value = 0;
        for (int i = 0; i < 5 && br.BaseStream.Position < limit; i++)
        {
            byte b = br.ReadByte();
            value = (value << 7) | (uint)(b & 0x7F);
            if ((b & 0x80) == 0) break;
        }
        return value;
    }
}
