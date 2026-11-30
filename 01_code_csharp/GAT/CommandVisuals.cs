using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public sealed class CommandVisuals
	{
		public enum PrimaryOutlineKind
		{
			Primary = 0,
			Dropoff = 1,
			Construction = 2
		}

		public readonly struct PrimaryOutlineEntry
		{
			public readonly Transform target;

			public readonly PrimaryOutlineKind kind;

			public PrimaryOutlineEntry(Transform target, PrimaryOutlineKind kind)
			{
				this.target = target;
				this.kind = kind;
			}
		}

		public enum HudKind
		{
			Dropoff = 0,
			Goto = 1,
			Construction = 2,
			Attack = 3,
			Pickup = 4,
			Locked = 5
		}

		private readonly Camera _camera;

		private readonly float _commandReachDistance;

		private readonly Mesh _quadMesh;

		private readonly Material _dropoffHudMaterial;

		private readonly Material _gotoHudMaterial;

		private readonly Material _constructionHudMaterial;

		private readonly Material _attackHudMaterial;

		private readonly Material _pickupHudMaterial;

		private readonly Material _lockedHudMaterial;

		private readonly Color _pickupHoverColor;

		private readonly Color _selectionColor;

		private readonly Color _constructionColor;

		private readonly GameObject _owner;

		private int? _hoveredRigidId;

		private int? _hoveredBoxId;

		private int? _suppressedHoverRigidId;

		private RigidTransform _hoveredRigid;

		private BuildPlanManager.BuildPlan _hoveredBuildPlan;

		private bool _hoverUsesSelectionColor;

		private readonly List<Renderer> _hoverRenderers = new List<Renderer>();

		private readonly List<Renderer> _primaryRenderers = new List<Renderer>();

		private readonly HashSet<Renderer> _primaryRendererSet = new HashSet<Renderer>();

		private readonly List<Renderer> _primaryDropoffRenderers = new List<Renderer>();

		private readonly HashSet<Renderer> _primaryDropoffRendererSet = new HashSet<Renderer>();

		private readonly List<Renderer> _constructionRenderers = new List<Renderer>();

		private readonly HashSet<Renderer> _constructionRendererSet = new HashSet<Renderer>();

		private readonly List<Renderer> _selectedRenderers = new List<Renderer>();

		private readonly HashSet<Renderer> _selectedRendererSet = new HashSet<Renderer>();

		private readonly List<Renderer> _scratchRenderers = new List<Renderer>();

		public int? HoveredRigidId => _hoveredRigidId;

		public int? HoveredBoxId => _hoveredBoxId;

		public RigidTransform HoveredRigid => _hoveredRigid;

		public BuildPlanManager.BuildPlan HoveredBuildPlan => _hoveredBuildPlan;

		public event Action onHoverChanged;

		public CommandVisuals(GameObject owner, Camera camera, float commandReachDistance, Mesh quadMesh, Material dropoffHudMaterial, Material gotoHudMaterial, Material constructionHudMaterial, Material attackHudMaterial, Material pickupHudMaterial, Material lockedHudMaterial, Color pickupHoverColor, Color selectionColor, Color constructionColor)
		{
			_owner = owner;
			_camera = camera;
			_commandReachDistance = commandReachDistance;
			_quadMesh = quadMesh;
			_dropoffHudMaterial = dropoffHudMaterial;
			_gotoHudMaterial = gotoHudMaterial;
			_constructionHudMaterial = constructionHudMaterial;
			_attackHudMaterial = attackHudMaterial;
			_pickupHudMaterial = pickupHudMaterial;
			_lockedHudMaterial = lockedHudMaterial;
			_pickupHoverColor = pickupHoverColor;
			_selectionColor = selectionColor;
			_constructionColor = constructionColor;
		}

		public void SuppressHover(RigidTransform rigid)
		{
			if (_hoveredRigidId.HasValue && (object)_hoveredRigid == rigid)
			{
				_suppressedHoverRigidId = _hoveredRigidId.Value;
			}
		}

		public void UpdateHoverOutline(ICollection<RigidTransform> selectedRigids)
		{
			if (_camera == null || World.Instance == null)
			{
				return;
			}
			int? num = null;
			int? num2 = null;
			Transform transform = null;
			bool flag = false;
			RigidTransform hoveredRigid = null;
			BuildPlanManager.BuildPlan buildPlan = null;
			if (World.buildPlanManager != null)
			{
				World.buildPlanManager.GetBuildPlan(_camera.transform.position, _camera.transform.forward, _commandReachDistance, out buildPlan);
			}
			bool flag2 = World.Raycast(_camera.transform.position, _camera.transform.forward, _commandReachDistance, out var hitInfo, CPUCollisionMask.DEFAULT | CPUCollisionMask.GAT_STATION);
			if (flag2 && hitInfo.cpuCollisionType == CPUCollisionType.GAT_STATION && hitInfo.boxId.HasValue && World.box3DManager != null && World.box3DManager.TryGetStation(hitInfo.boxId.Value, out var _))
			{
				num2 = hitInfo.boxId;
			}
			else if (flag2 && hitInfo.rigidId.HasValue)
			{
				if (!_suppressedHoverRigidId.HasValue || hitInfo.rigidId.Value != _suppressedHoverRigidId.Value)
				{
					_suppressedHoverRigidId = null;
					RigidTransform rigidTransform = (RigidTransform.TryGetById(hitInfo.rigidId.Value, out var rigid) ? rigid : null);
					if (rigidTransform != null && rigidTransform.transform != null && rigidTransform.CommandShape != GATPickupBehavior.CommandShape.NONE)
					{
						num = hitInfo.rigidId.Value;
						transform = rigidTransform.transform;
						hoveredRigid = rigidTransform;
						flag = selectedRigids.Contains(rigidTransform);
					}
				}
			}
			else
			{
				_suppressedHoverRigidId = null;
			}
			if (num != _hoveredRigidId || num2 != _hoveredBoxId || buildPlan != _hoveredBuildPlan || flag != _hoverUsesSelectionColor)
			{
				_hoveredRigidId = num;
				_hoveredBoxId = num2;
				_hoveredRigid = hoveredRigid;
				_hoveredBuildPlan = buildPlan;
				_hoverUsesSelectionColor = flag;
				onHoverChanged?.Invoke();
				_hoverRenderers.Clear();
				Color? color = null;
				float value = 1f;
				if (transform != null)
				{
					transform.GetComponentsInChildren(_hoverRenderers);
					color = (flag ? (_selectionColor + Color.white * 0.5f) : (_pickupHoverColor + Color.white * 0.5f));
					value = (flag ? 2f : 1f);
				}
				OutlineManager instance = OutlineManager.Instance;
				if (!(instance == null))
				{
					instance.SetRendererGroupOutline(_hoverRenderers, color, value);
					RefreshSelectionOutline(selectedRigids);
				}
			}
		}

		public void RefreshSelectionOutline(ICollection<RigidTransform> selectedRigids)
		{
			OutlineManager instance = OutlineManager.Instance;
			if (instance == null)
			{
				return;
			}
			_selectedRenderers.Clear();
			_selectedRendererSet.Clear();
			foreach (RigidTransform selectedRigid in selectedRigids)
			{
				if (selectedRigid == null || selectedRigid.transform == null || selectedRigid == _hoveredRigid)
				{
					continue;
				}
				_scratchRenderers.Clear();
				selectedRigid.transform.GetComponentsInChildren(_scratchRenderers);
				for (int i = 0; i < _scratchRenderers.Count; i++)
				{
					Renderer renderer = _scratchRenderers[i];
					if (renderer != null && _selectedRendererSet.Add(renderer))
					{
						_selectedRenderers.Add(renderer);
					}
				}
			}
			Color? color = ((_selectedRenderers.Count > 0) ? new Color?(_selectionColor) : ((Color?)null));
			instance.SetRendererGroupOutline(_selectedRenderers, color, 1f);
		}

		public void RefreshPrimaryOutline(List<PrimaryOutlineEntry> entries)
		{
			OutlineManager instance = OutlineManager.Instance;
			if (instance == null)
			{
				return;
			}
			_primaryRenderers.Clear();
			_primaryRendererSet.Clear();
			_primaryDropoffRenderers.Clear();
			_primaryDropoffRendererSet.Clear();
			_constructionRenderers.Clear();
			_constructionRendererSet.Clear();
			for (int i = 0; i < entries.Count; i++)
			{
				PrimaryOutlineEntry primaryOutlineEntry = entries[i];
				if (primaryOutlineEntry.target == null)
				{
					continue;
				}
				_scratchRenderers.Clear();
				primaryOutlineEntry.target.GetComponentsInChildren(_scratchRenderers);
				for (int j = 0; j < _scratchRenderers.Count; j++)
				{
					Renderer renderer = _scratchRenderers[j];
					if (renderer == null)
					{
						continue;
					}
					switch (primaryOutlineEntry.kind)
					{
					case PrimaryOutlineKind.Construction:
						if (_constructionRendererSet.Add(renderer))
						{
							_constructionRenderers.Add(renderer);
						}
						break;
					case PrimaryOutlineKind.Dropoff:
						if (_primaryDropoffRendererSet.Add(renderer))
						{
							_primaryDropoffRenderers.Add(renderer);
						}
						break;
					default:
						if (_primaryRendererSet.Add(renderer))
						{
							_primaryRenderers.Add(renderer);
						}
						break;
					}
				}
			}
			instance.SetRendererGroupOutline(_primaryRenderers, (_primaryRenderers.Count > 0) ? new Color?(_pickupHoverColor) : ((Color?)null), 1f);
			instance.SetRendererGroupOutline(_primaryDropoffRenderers, (_primaryDropoffRenderers.Count > 0) ? new Color?(_selectionColor) : ((Color?)null), 1f);
			instance.SetRendererGroupOutline(_constructionRenderers, (_constructionRenderers.Count > 0) ? new Color?(_constructionColor) : ((Color?)null), 1f);
		}

		public void ClearOutline()
		{
			_hoveredRigidId = null;
			_hoveredBoxId = null;
			_hoveredRigid = null;
			_hoveredBuildPlan = null;
			_hoverUsesSelectionColor = false;
			_hoverRenderers.Clear();
			_primaryRenderers.Clear();
			_primaryRendererSet.Clear();
			_primaryDropoffRenderers.Clear();
			_primaryDropoffRendererSet.Clear();
			_constructionRenderers.Clear();
			_constructionRendererSet.Clear();
			_selectedRenderers.Clear();
			_selectedRendererSet.Clear();
			OutlineManager instance = OutlineManager.Instance;
			if (!(instance == null))
			{
				instance.SetRendererGroupOutline(_hoverRenderers, null, 1f);
				instance.SetRendererGroupOutline(_primaryRenderers, null, 1f);
				instance.SetRendererGroupOutline(_primaryDropoffRenderers, null, 1f);
				instance.SetRendererGroupOutline(_constructionRenderers, null, 1f);
				instance.SetRendererGroupOutline(_selectedRenderers, null, 1f);
			}
		}

		public void DrawHud(HudKind kind, Vector3 position)
		{
			if (!(_camera == null) && !(_quadMesh == null))
			{
				Material material = kind switch
				{
					HudKind.Dropoff => _dropoffHudMaterial, 
					HudKind.Goto => _gotoHudMaterial, 
					HudKind.Construction => _constructionHudMaterial, 
					HudKind.Attack => _attackHudMaterial, 
					HudKind.Pickup => _pickupHudMaterial, 
					HudKind.Locked => _lockedHudMaterial, 
					_ => null, 
				};
				if (!(material == null))
				{
					Matrix4x4 matrix = Matrix4x4.TRS(position, Quaternion.identity, Vector3.one);
					Graphics.DrawMesh(_quadMesh, matrix, material, _owner.layer, _camera);
				}
			}
		}
	}
}
