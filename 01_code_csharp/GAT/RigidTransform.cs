using System;
using UnityEngine;

namespace GAT
{
	[DisallowMultipleComponent]
	public class RigidTransform : MonoBehaviour
	{
		[SerializeField]
		private Vector3 collisionCenter1;

		[SerializeField]
		private Vector3 collisionCenter2 = Vector3.up;

		[SerializeField]
		private Vector3 collisionSize = Vector3.one;

		[SerializeField]
		private bool capsuleCollider;

		[SerializeField]
		private float collisionRadius = 0.5f;

		[SerializeField]
		private CarryInfo handCarryInfo;

		[SerializeField]
		private CarryInfo holsterCarryInfo;

		[SerializeField]
		private float carryOffset = 0.75f;

		[SerializeField]
		private Vector3 carryRotationOffset = Vector3.zero;

		[SerializeField]
		private GATPickupBehavior.CommandShape commandShape;

		[SerializeField]
		private bool preventPlayerRunningWhileHolding;

		[SerializeField]
		private ConstructionMaterial selfMaterial;

		public RigidItemSpawn[] axeSpawnGroups = Array.Empty<RigidItemSpawn>();

		private int _shapeId = -1;

		private bool frozen;

		private bool isCarried;

		private bool hasOriginalFilter;

		private Handle fakeGATHandle = Handle.Null;

		public int id => _shapeId;

		public Handle FakeGATHandle => fakeGATHandle;

		public CarryInfo HandCarryInfo => handCarryInfo;

		public CarryInfo HolsterCarryInfo => holsterCarryInfo;

		public float CarryOffset => carryOffset;

		public Vector3 CarryRotationOffset => carryRotationOffset;

		public GATPickupBehavior.CommandShape CommandShape => commandShape;

		public bool PreventPlayerRunningWhileHolding => preventPlayerRunningWhileHolding;

		public bool IsCarried => isCarried;

		public bool IsFrozen => frozen;

		public Vector3 LinearVelocity
		{
			get
			{
				if (!(World.box3DManager != null) || !World.box3DManager.TryGetBoxVelocity(_shapeId, out var velocity))
				{
					return Vector3.zero;
				}
				return velocity;
			}
		}

		public ConstructionMaterial SelfMaterial => selfMaterial;

		public Vector3 position
		{
			get
			{
				if (!(World.box3DManager != null) || !World.box3DManager.TryGetBoxTransform(_shapeId, out var result, out var _))
				{
					return base.transform.position;
				}
				return result;
			}
			set
			{
				SetPosition(value);
			}
		}

		public Quaternion rotation
		{
			get
			{
				if (!(World.box3DManager != null) || !World.box3DManager.TryGetBoxTransform(_shapeId, out var _, out var result))
				{
					return base.transform.rotation;
				}
				return result;
			}
			set
			{
				SetRotation(value);
			}
		}

		public event Action onGrabbed;

		public static bool TryGetById(int id, out RigidTransform rigid)
		{
			rigid = null;
			if (World.box3DManager != null)
			{
				return World.box3DManager.TryGetRigid(id, out rigid);
			}
			return false;
		}

		public void SetPosition(Vector3 value)
		{
			if (World.box3DManager != null && World.box3DManager.TryGetBoxTransform(_shapeId, out var _, out var quaternion))
			{
				World.box3DManager.SetBoxTransform(_shapeId, value, quaternion);
			}
			base.transform.position = value;
		}

		public void SetFakeGATHandle(Handle handle)
		{
			fakeGATHandle = handle;
		}

		public void SetRotation(Quaternion value)
		{
			if (World.box3DManager != null && World.box3DManager.TryGetBoxTransform(_shapeId, out var vector, out var _))
			{
				World.box3DManager.SetBoxTransform(_shapeId, vector, value);
			}
			base.transform.rotation = value;
		}

		public void SetFrozen(bool value)
		{
			if (frozen != value && _shapeId >= 0)
			{
				frozen = value;
				World.box3DManager?.SetBoxType(_shapeId, frozen);
				if (frozen)
				{
					ZeroVelocities();
				}
			}
		}

		public void ZeroVelocities()
		{
			World.box3DManager?.ZeroBoxVelocities(_shapeId);
		}

		public void SetLinearVelocity(Vector3 velocity)
		{
			World.box3DManager?.SetBoxVelocity(_shapeId, velocity);
		}

		public void SetCarriedState(bool carried)
		{
			if (isCarried != carried && _shapeId >= 0)
			{
				isCarried = carried;
				if (carried)
				{
					NotifyGrabbed();
				}
				SetFrozen(carried);
				ulong maskBits = Box3DManager.GetMaskBits(CPUCollisionMask.DEFAULT);
				if (carried)
				{
					hasOriginalFilter = true;
					World.box3DManager?.SetBoxFilter(_shapeId, maskBits, 0uL);
					ZeroVelocities();
				}
				else if (hasOriginalFilter)
				{
					World.box3DManager?.SetBoxFilter(_shapeId, maskBits, maskBits);
				}
			}
		}

		public void NotifyGrabbed()
		{
			onGrabbed?.Invoke();
		}

		public void RestoreRuntimeState(Vector3 restoredPosition, Quaternion restoredRotation, Vector3 restoredVelocity, bool restoredFrozen, bool restoredCarried)
		{
			if (_shapeId >= 0)
			{
				World.box3DManager?.SetBoxTransform(_shapeId, restoredPosition, restoredRotation);
				base.transform.SetPositionAndRotation(restoredPosition, restoredRotation);
				isCarried = restoredCarried;
				frozen = restoredFrozen | restoredCarried;
				hasOriginalFilter = restoredCarried;
				World.box3DManager?.SetBoxType(_shapeId, frozen);
				ulong maskBits = Box3DManager.GetMaskBits(CPUCollisionMask.DEFAULT);
				World.box3DManager?.SetBoxFilter(_shapeId, maskBits, restoredCarried ? 0 : maskBits);
				if (frozen)
				{
					ZeroVelocities();
				}
				else
				{
					SetLinearVelocity(restoredVelocity);
				}
			}
		}

		private void OnEnable()
		{
			if (World.box3DManager == null)
			{
				_shapeId = -1;
				return;
			}
			Vector3 lossyScale = base.transform.lossyScale;
			if (capsuleCollider)
			{
				Vector3 localCenter = Vector3.Scale(collisionCenter1, lossyScale);
				Vector3 localCenter2 = Vector3.Scale(collisionCenter2, lossyScale);
				float radius = collisionRadius * Mathf.Max(Mathf.Abs(lossyScale.x), Mathf.Abs(lossyScale.y), Mathf.Abs(lossyScale.z));
				_shapeId = World.box3DManager.CreateDynamicCapsule(base.transform.position, base.transform.rotation, radius, localCenter, localCenter2, this);
			}
			else
			{
				Vector3 localCenter3 = Vector3.Scale(collisionCenter1, lossyScale);
				_shapeId = World.box3DManager.CreateDynamicBox(base.transform.position, base.transform.rotation, Vector3.Scale(collisionSize, lossyScale), localCenter3, this);
			}
		}

		private void OnDisable()
		{
			World.box3DManager?.RemoveBox(_shapeId);
			_shapeId = -1;
			frozen = false;
			isCarried = false;
			hasOriginalFilter = false;
			onGrabbed = null;
		}

		private void FixedUpdate()
		{
			if (_shapeId >= 0)
			{
				World.heightfield?.EnsureHeightfieldChunk(base.transform.position.x, base.transform.position.z);
				if (!frozen && World.box3DManager != null && World.box3DManager.TryGetBoxTransform(_shapeId, out var vector, out var quaternion))
				{
					base.transform.SetPositionAndRotation(vector, quaternion);
				}
			}
		}

		private void OnDrawGizmos()
		{
			Matrix4x4 matrix = Gizmos.matrix;
			Color color = Gizmos.color;
			Gizmos.color = Color.magenta;
			if (capsuleCollider)
			{
				Vector3 lossyScale = base.transform.lossyScale;
				Vector3 center = Vector3.Scale(collisionCenter1, lossyScale);
				Vector3 center2 = Vector3.Scale(collisionCenter2, lossyScale);
				float radius = collisionRadius * Mathf.Max(Mathf.Abs(lossyScale.x), Mathf.Abs(lossyScale.y), Mathf.Abs(lossyScale.z));
				Gizmos.matrix = Matrix4x4.TRS(base.transform.position, base.transform.rotation, Vector3.one);
				DrawWireCapsule(center, center2, radius);
			}
			else
			{
				Gizmos.matrix = base.transform.localToWorldMatrix;
				Gizmos.DrawWireCube(collisionCenter1, collisionSize);
			}
			Gizmos.matrix = matrix;
			Gizmos.color = color;
		}

		private static void DrawWireCapsule(Vector3 center1, Vector3 center2, float radius)
		{
			Gizmos.DrawWireSphere(center1, radius);
			Gizmos.DrawWireSphere(center2, radius);
			Vector3 lhs = center2 - center1;
			float magnitude = lhs.magnitude;
			if (!(magnitude <= 1E-05f))
			{
				lhs /= magnitude;
				Vector3 vector = Vector3.Cross(lhs, Vector3.up);
				if (vector.sqrMagnitude <= 1E-05f)
				{
					vector = Vector3.Cross(lhs, Vector3.right);
				}
				vector = vector.normalized * radius;
				Vector3 vector2 = Vector3.Cross(lhs, vector).normalized * radius;
				Gizmos.DrawLine(center1 + vector, center2 + vector);
				Gizmos.DrawLine(center1 - vector, center2 - vector);
				Gizmos.DrawLine(center1 + vector2, center2 + vector2);
				Gizmos.DrawLine(center1 - vector2, center2 - vector2);
			}
		}
	}
}
