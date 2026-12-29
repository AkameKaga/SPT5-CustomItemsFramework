using Fika.Core.Networking.LiteNetLib.Utils;

namespace CustomItems.Fika.Packets;

/// <summary>
/// Sent by Fika clients on raid join to verify that host &amp; clients share identical
/// Custom Items Framework manifest hashes (IDs, gameplay signatures, models, icons, audio).
/// </summary>
public struct ManifestHashPacket : INetSerializable
{
    public int SenderNetId;
    public string ManifestHash;
    public int ItemCount;

    public readonly void Serialize(NetDataWriter writer)
    {
        writer.Put(SenderNetId);
        writer.Put(ManifestHash ?? string.Empty);
        writer.Put(ItemCount);
    }

    public void Deserialize(NetDataReader reader)
    {
        SenderNetId = reader.GetInt();
        ManifestHash = reader.GetString();
        ItemCount = reader.GetInt();
    }
}

/// <summary>
/// Sent by FikaServer back to a mismatched client to warn about configuration drift.
/// </summary>
public struct ManifestMismatchNoticePacket : INetSerializable
{
    public string HostHash;
    public int HostItemCount;

    public readonly void Serialize(NetDataWriter writer)
    {
        writer.Put(HostHash ?? string.Empty);
        writer.Put(HostItemCount);
    }

    public void Deserialize(NetDataReader reader)
    {
        HostHash = reader.GetString();
        HostItemCount = reader.GetInt();
    }
}

/// <summary>
/// Synchronizes custom item multi-stage audio playback &amp; cancellation across Fika players.
/// Action: 0 = PlayStage, 1 = StopSession.
/// UseSeq distinguishes consecutive uses by the same player so back-to-back sessions never cancel each other's End audio.
/// </summary>
public struct CustomItemAudioPacket : INetSerializable
{
    public int PlayerNetId;
    public byte Action;
    public string ItemTpl;
    public string Stage;
    public ushort UseSeq;

    public readonly void Serialize(NetDataWriter writer)
    {
        writer.Put(PlayerNetId);
        writer.Put(Action);
        writer.Put(ItemTpl ?? string.Empty);
        writer.Put(Stage ?? string.Empty);
        writer.Put(UseSeq);
    }

    public void Deserialize(NetDataReader reader)
    {
        PlayerNetId = reader.GetInt();
        Action = reader.GetByte();
        ItemTpl = reader.GetString();
        Stage = reader.GetString();
        UseSeq = reader.AvailableBytes >= 2 ? reader.GetUShort() : (ushort)0;
    }
}
