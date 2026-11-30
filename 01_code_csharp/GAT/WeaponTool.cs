using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public class WeaponTool : Tool
	{
		[SerializeField]
		private float maxDistance = 50f;

		[SerializeField]
		private string particleType;

		[SerializeField]
		private Color selectColor = new Color(1f, 0.6f, 0f, 1f);

		private int? _hoveredRigidId;

		private readonly List<Renderer> _scratchRenderers = new List<Renderer>();

		private void Update()
		{
			UpdateHoverOutline();
		}

		private void OnDisable()
		{
			ClearOutline();
		}

		private void UpdateHoverOutline()
		{
			HandService hand = PlayerController.hand;
			if (hand == null)
			{
				ClearOutline();
				return;
			}
			int? num = null;
			Transform transform = null;
			if (hand.TryGetLastWorldHit(maxDistance, out var hit) && hit.rigidId.HasValue)
			{
				RigidTransform rigidTransform = (RigidTransform.TryGetById(hit.rigidId.Value, out var rigid) ? rigid : null);
				if (rigidTransform != null && rigidTransform.transform != null)
				{
					num = hit.rigidId.Value;
					transform = rigidTransform.transform;
				}
			}
			if (num == _hoveredRigidId)
			{
				return;
			}
			_hoveredRigidId = num;
			OutlineManager instance = OutlineManager.Instance;
			if (!(instance == null))
			{
				_scratchRenderers.Clear();
				Color? color = null;
				if (transform != null)
				{
					transform.GetComponentsInChildren(_scratchRenderers);
					color = selectColor;
				}
				instance.SetRendererGroupOutline(_scratchRenderers, color, 1f);
			}
		}

		private void ClearOutline()
		{
			_hoveredRigidId = null;
			_scratchRenderers.Clear();
			OutlineManager.Instance?.SetRendererGroupOutline(_scratchRenderers, null, 1f);
		}

		public override void UseToolPrimary(bool started)
		{
			if (started)
			{
				HandService hand = PlayerController.hand;
				if (!(hand == null) && hand.TryGetLastWorldHit(maxDistance, out var hit))
				{
					World.Instance.SpawnParticles(hit.point, hit.normal, particleType);
				}
			}
		}
	}
}
