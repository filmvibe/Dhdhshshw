using System;
using System.Collections.Generic;
using Box3d;
using Box3d.Hybrid;
using Unity.Mathematics;
using UnityEngine;

namespace GAT
{
	public class Box3DManager : MonoBehaviour
	{
		public readonly struct Hit
		{
			public readonly int shapeId;

			public readonly CPUCollisionType type;

			public readonly object entity;

			public readonly Vector3 point;

			public readonly Vector3 normal;

			public readonly float fraction;

			public Hit(int shapeId, CPUCollisionType type, object entity, Vector3 point, Vector3 normal, float fraction)
			{
				this.shapeId = shapeId;
				this.type = type;
				this.entity = entity;
				this.point = point;
				this.normal = normal;
				this.fraction = fraction;
			}
		}

		private sealed class Shape
		{
			public Body body;

			public Box3d.Shape shape;

			public CPUCollisionType type;

			public PlatformAttributes platformAttributes;

			public object entity;
		}

		[Header("Surface Material")]
		[SerializeField]
		[Range(0f, 1f)]
		private float friction = 0.8f;

		[SerializeField]
		[Min(0f)]
		private float rollingResistance = 0.1f;

		private int nextShapeId = 1;

		private readonly Dictionary<int, Shape> shapesById = new Dictionary<int, Shape>();

		private readonly Dictionary<int, RigidTransform> rigidsByShapeId = new Dictionary<int, RigidTransform>();

		private readonly Dictionary<int, BuildPlanManager.BuildPlan> buildPlansByShapeId = new Dictionary<int, BuildPlanManager.BuildPlan>();

		private readonly Dictionary<int, GATStation> stationsByShapeId = new Dictionary<int, GATStation>();

		private RayHit[] raycastHitBuffer = Array.Empty<RayHit>();

		private ShapeId[] overlapShapeIdBuffer = Array.Empty<ShapeId>();

		public static ulong GetMaskBits(CPUCollisionMask mask)
		{
			return (ulong)mask;
		}

		public static CPUCollisionMask GetMask(CPUCollisionType type)
		{
			return (CPUCollisionMask)(1L << (int)type);
		}

		public ShapeDef CreateShapeDef()
		{
			ShapeDef result = ShapeDef.Default;
			result.BaseMaterial.Friction = friction;
			result.BaseMaterial.RollingResistance = rollingResistance;
			return result;
		}

		public bool TryGetRigid(int shapeId, out RigidTransform rigid)
		{
			return rigidsByShapeId.TryGetValue(shapeId, out rigid);
		}

		public bool HasShape(int shapeId)
		{
			return shapesById.ContainsKey(shapeId);
		}

		public bool TryGetStation(int shapeId, out GATStation station)
		{
			return stationsByShapeId.TryGetValue(shapeId, out station);
		}

		public bool TryGetPlatformAttributes(int shapeId, out PlatformAttributes platformAttributes)
		{
			if (shapesById.TryGetValue(shapeId, out var value))
			{
				platformAttributes = value.platformAttributes;
				return true;
			}
			platformAttributes = PlatformAttributes.NONE;
			return false;
		}

		public void GetStations(List<GATStation> results)
		{
			results.Clear();
			foreach (GATStation value in stationsByShapeId.Values)
			{
				if (value != null && !results.Contains(value))
				{
					results.Add(value);
				}
			}
		}

		public int CreateStaticBox(Vector3 position, Quaternion rotation, Vector3 size, CPUCollisionType type, object entity = null, PlatformAttributes platformAttributes = PlatformAttributes.NONE)
		{
			return CreateBox(position, rotation, size, Vector3.zero, BodyType.Static, type, entity, platformAttributes);
		}

		public int CreateKinematicBox(Vector3 position, Quaternion rotation, Vector3 size, CPUCollisionType type, object entity = null)
		{
			return CreateBox(position, rotation, size, Vector3.zero, BodyType.Kinematic, type, entity, PlatformAttributes.NONE);
		}

		public int CreateDynamicBox(Vector3 position, Quaternion rotation, Vector3 size, Vector3 localCenter, RigidTransform rigid)
		{
			return CreateBox(position, rotation, size, localCenter, BodyType.Dynamic, CPUCollisionType.DEFAULT, rigid, PlatformAttributes.NONE);
		}

		public int CreateDynamicCapsule(Vector3 position, Quaternion rotation, float radius, Vector3 localCenter1, Vector3 localCenter2, RigidTransform rigid)
		{
			return CreateCapsule(position, rotation, radius, localCenter1, localCenter2, BodyType.Dynamic, CPUCollisionType.DEFAULT, rigid);
		}

		public void RemoveBox(int shapeId)
		{
			if (shapesById.TryGetValue(shapeId, out var value))
			{
				rigidsByShapeId.Remove(shapeId);
				buildPlansByShapeId.Remove(shapeId);
				stationsByShapeId.Remove(shapeId);
				shapesById.Remove(shapeId);
				if (value.body.IsValid)
				{
					value.body.Destroy();
				}
			}
		}

		public bool TryRaycast(Vector3 origin, Vector3 displacement, CPUCollisionMask mask, out Hit hit)
		{
			hit = default;
			if (!TryGetWorld(out var world) || displacement.sqrMagnitude < 1E-06f)
			{
				return false;
			}
			RayResult rayResult = world.World.CastRayClosest(origin, displacement, CreateFilter(mask));
			if (!rayResult.Hit || !TryGetBox(rayResult.ShapeId, out var shapeId, out var box))
			{
				return false;
			}
			hit = new Hit(shapeId, box.type, box.entity, rayResult.Point, rayResult.Normal, rayResult.Fraction);
			return true;
		}

		public void RaycastAll(Vector3 origin, Vector3 displacement, CPUCollisionMask mask, List<Hit> hits)
		{
			hits.Clear();
			if (!TryGetWorld(out var world) || displacement.sqrMagnitude < 1E-06f)
			{
				return;
			}
			int num = Mathf.Max(1, shapesById.Count);
			if (raycastHitBuffer.Length < num)
			{
				raycastHitBuffer = new RayHit[num];
			}
			int num2 = world.World.CastRay(origin, displacement, CreateFilter(mask), new Span<RayHit>(raycastHitBuffer, 0, num));
			for (int i = 0; i < num2; i++)
			{
				RayHit rayHit = raycastHitBuffer[i];
				if (TryGetBox(rayHit.ShapeId, out var shapeId, out var box))
				{
					hits.Add(new Hit(shapeId, box.type, box.entity, rayHit.Point, rayHit.Normal, rayHit.Fraction));
				}
			}
		}

		public bool TryRaycastEntity<T>(Vector3 origin, Vector3 displacement, CPUCollisionMask mask, out T entity, out Hit hit) where T : class
		{
			entity = null;
			if (!TryRaycast(origin, displacement, mask, out hit))
			{
				return false;
			}
			entity = hit.entity as T;
			return entity != null;
		}

		public void SphereOverlapEntities<T>(Vector3 center, float radius, CPUCollisionMask mask, List<T> results) where T : class
		{
			results.Clear();
			if (radius <= 0f || !TryGetWorld(out var world))
			{
				return;
			}
			int num = Mathf.Max(1, shapesById.Count);
			if (overlapShapeIdBuffer.Length < num)
			{
				overlapShapeIdBuffer = new ShapeId[num];
			}
			Span<ShapeId> results2 = overlapShapeIdBuffer;
			Span<float3> span = stackalloc float3[1] { float3.zero };
			int num2 = world.World.OverlapShape(center, span, radius, CreateFilter(mask), results2);
			for (int i = 0; i < num2; i++)
			{
				if (TryGetBox(results2[i], out var _, out var box) && box.entity is T item && !results.Contains(item))
				{
					results.Add(item);
				}
			}
		}

		public void SetBoxTransform(int shapeId, Vector3 position, Quaternion rotation)
		{
			if (shapesById.TryGetValue(shapeId, out var value) && value.body.IsValid)
			{
				value.body.SetTransform(position, rotation);
			}
		}

		public bool TryGetBoxTransform(int shapeId, out Vector3 position, out Quaternion rotation)
		{
			position = default;
			rotation = default;
			if (!shapesById.TryGetValue(shapeId, out var value) || !value.body.IsValid)
			{
				return false;
			}
			position = value.body.Position;
			rotation = value.body.Rotation;
			return true;
		}

		public bool TryGetBoxVelocity(int shapeId, out Vector3 velocity)
		{
			velocity = default;
			if (!shapesById.TryGetValue(shapeId, out var value) || !value.body.IsValid)
			{
				return false;
			}
			velocity = value.body.LinearVelocity;
			return true;
		}

		public void SetBoxType(int shapeId, bool frozen)
		{
			if (shapesById.TryGetValue(shapeId, out var value) && value.body.IsValid)
			{
				value.body.SetType(frozen ? BodyType.Kinematic : BodyType.Dynamic);
			}
		}

		public void SetBoxMotionLocks(int shapeId, MotionLocks motionLocks)
		{
			if (shapesById.TryGetValue(shapeId, out var value) && value.body.IsValid)
			{
				value.body.SetMotionLocks(motionLocks);
			}
		}

		public void SetBoxVelocity(int shapeId, Vector3 velocity)
		{
			if (shapesById.TryGetValue(shapeId, out var value) && value.body.IsValid)
			{
				value.body.LinearVelocity = velocity;
				value.body.SetAwake(awake: true);
			}
		}

		public void ApplyBoxForceAtPoint(int shapeId, Vector3 force, Vector3 point)
		{
			if (shapesById.TryGetValue(shapeId, out var value) && value.body.IsValid)
			{
				value.body.ApplyForce(force, point, wake: true);
			}
		}

		public void ZeroBoxVelocities(int shapeId)
		{
			if (shapesById.TryGetValue(shapeId, out var value) && value.body.IsValid)
			{
				value.body.LinearVelocity = float3.zero;
				value.body.AngularVelocity = float3.zero;
			}
		}

		public void SetBoxFilter(int shapeId, ulong categoryBits, ulong maskBits)
		{
			if (shapesById.TryGetValue(shapeId, out var value) && value.shape.IsValid)
			{
				CollisionFilter filter = value.shape.GetFilter();
				filter.CategoryBits = categoryBits;
				filter.MaskBits = maskBits;
				value.shape.SetFilter(filter, invokeContacts: true);
			}
		}

		private int CreateBox(Vector3 position, Quaternion rotation, Vector3 size, Vector3 localCenter, BodyType bodyType, CPUCollisionType type, object entity, PlatformAttributes platformAttributes)
		{
			if (!TryGetWorld(out var world))
			{
				return -1;
			}
			if (type == CPUCollisionType.GAT_STATION && !(entity is GATStation))
			{
				Debug.LogError("[Box3DManager] GAT_STATION boxes require a GATStation entity.");
				return -1;
			}
			int num = nextShapeId++;
			BodyDef def = BodyDef.Default;
			def.Type = bodyType;
			def.Position = position;
			def.Rotation = rotation;
			Body body = world.World.CreateBody(in def);
			BoxHull hull = BoxHull.CreateOffset(Mathf.Max(0.001f, Mathf.Abs(size.x) * 0.5f), Mathf.Max(0.001f, Mathf.Abs(size.y) * 0.5f), Mathf.Max(0.001f, Mathf.Abs(size.z) * 0.5f), localCenter);
			Box3d.Shape shape = body.CreateHullShape(CreateShapeDef(), in hull);
			shape.UserData = (IntPtr)num;
			shape.SetFilter(CreateCollisionFilter(GetMask(type)), invokeContacts: true);
			shapesById.Add(num, new Shape
			{
				body = body,
				shape = shape,
				type = type,
				platformAttributes = platformAttributes,
				entity = entity
			});
			RegisterEntity(num, type, entity);
			return num;
		}

		private int CreateCapsule(Vector3 position, Quaternion rotation, float radius, Vector3 localCenter1, Vector3 localCenter2, BodyType bodyType, CPUCollisionType type, object entity)
		{
			if (!TryGetWorld(out var world))
			{
				return -1;
			}
			if (type == CPUCollisionType.GAT_STATION && !(entity is GATStation))
			{
				Debug.LogError("[Box3DManager] GAT_STATION boxes require a GATStation entity.");
				return -1;
			}
			int num = nextShapeId++;
			BodyDef def = BodyDef.Default;
			def.Type = bodyType;
			def.Position = position;
			def.Rotation = rotation;
			Body body = world.World.CreateBody(in def);
			Box3d.Shape shape = body.CreateCapsuleShape(CreateShapeDef(), new Capsule
			{
				Center1 = localCenter1,
				Center2 = localCenter2,
				Radius = Mathf.Max(0.001f, Mathf.Abs(radius))
			});
			shape.UserData = (IntPtr)num;
			shape.SetFilter(CreateCollisionFilter(GetMask(type)), invokeContacts: true);
			shapesById.Add(num, new Shape
			{
				body = body,
				shape = shape,
				type = type,
				entity = entity
			});
			RegisterEntity(num, type, entity);
			return num;
		}

		private void RegisterEntity(int shapeId, CPUCollisionType type, object entity)
		{
			switch (type)
			{
			case CPUCollisionType.DEFAULT:
				if (entity is RigidTransform value2)
				{
					rigidsByShapeId.Add(shapeId, value2);
				}
				break;
			case CPUCollisionType.BUILD_PLAN:
				if (entity is BuildPlanManager.BuildPlan value3)
				{
					buildPlansByShapeId.Add(shapeId, value3);
				}
				break;
			case CPUCollisionType.GAT_STATION:
				if (entity is GATStation value)
				{
					stationsByShapeId.Add(shapeId, value);
				}
				break;
			}
		}

		private static QueryFilter CreateFilter(CPUCollisionMask mask)
		{
			ulong maskBits = GetMaskBits(mask);
			QueryFilter result = QueryFilter.Default;
			result.CategoryBits = maskBits;
			result.MaskBits = maskBits;
			return result;
		}

		private static CollisionFilter CreateCollisionFilter(CPUCollisionMask mask)
		{
			ulong maskBits = GetMaskBits(mask);
			CollisionFilter result = CollisionFilter.Default;
			result.CategoryBits = maskBits;
			result.MaskBits = maskBits;
			return result;
		}

		private bool TryGetBox(ShapeId box3DshapeId, out int shapeId, out Shape box)
		{
			shapeId = -1;
			box = null;
			if (box3DshapeId.IsNull)
			{
				return false;
			}
			Box3d.Shape shape = new Box3d.Shape
			{
				Id = box3DshapeId
			};
			if (!shape.IsValid)
			{
				return false;
			}
			shapeId = shape.UserData.ToInt32();
			return shapesById.TryGetValue(shapeId, out box);
		}

		private static bool TryGetWorld(out Box3dWorld world)
		{
			world = Box3dWorld.Instance;
			if (world != null)
			{
				return world.World.IsValid;
			}
			return false;
		}

		private void OnDestroy()
		{
			int[] array = new int[shapesById.Count];
			shapesById.Keys.CopyTo(array, 0);
			for (int i = 0; i < array.Length; i++)
			{
				RemoveBox(array[i]);
			}
		}
	}
}
