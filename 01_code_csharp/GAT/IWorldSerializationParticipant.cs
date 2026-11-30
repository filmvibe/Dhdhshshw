namespace GAT
{
	public interface IWorldSerializationParticipant
	{
		void RegisterWorldSerialization(WorldSerializer serializer);
	}
}
