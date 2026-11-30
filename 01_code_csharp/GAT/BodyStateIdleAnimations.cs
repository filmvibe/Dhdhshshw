using System;
using UnityEngine;

namespace GAT
{
	[Serializable]
	public sealed class BodyStateIdleAnimations
	{
		[SerializeField]
		public IdleAnimation[] animations = Array.Empty<IdleAnimation>();
	}
}
