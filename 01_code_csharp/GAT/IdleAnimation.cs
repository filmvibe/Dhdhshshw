using System;
using UnityEngine;

namespace GAT
{
	[Serializable]
	public sealed class IdleAnimation
	{
		[SerializeField]
		public string animation;

		[SerializeField]
		public bool allowIfAngry;
	}
}
