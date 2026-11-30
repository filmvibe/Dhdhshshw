using System;

namespace GAT
{
	[Serializable]
	public class DoorBuildPartPair
	{
		public BuildPart closedState;

		public BuildPart openState;

		public BuildPart noDoorState;

		public DoorAnimation animationPrefab;

		public AudioGroup openAudioGroup;

		public AudioGroup closeAudioGroup;
	}
}
