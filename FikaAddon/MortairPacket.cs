using Fika.Core.Networking.LiteNetLib.Utils;
using UnityEngine;

namespace Mortar.Fika
{
    internal enum PacketKind : byte
    {
        Ready,
        Settings,
        Strike,
        Warning,
        Alert,
        Busy,
        Eye,
        Siren
    }

    internal struct MortairPacket : INetSerializable
    {
        public PacketKind Kind;
        public int NetId;
        public Vector3 Position;
        public string Text;
        public bool Flag;

        public void Serialize(NetDataWriter writer)
        {
            writer.Put((byte)Kind);
            writer.Put(NetId);
            writer.Put(Position.x);
            writer.Put(Position.y);
            writer.Put(Position.z);
            writer.Put(Text ?? string.Empty);
            writer.Put(Flag);
        }

        public void Deserialize(NetDataReader reader)
        {
            Kind = (PacketKind)reader.GetByte();
            NetId = reader.GetInt();
            Position = new Vector3(reader.GetFloat(), reader.GetFloat(), reader.GetFloat());
            Text = reader.GetString();
            Flag = reader.GetBool();
        }
    }
}
