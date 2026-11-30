using UnityEngine;
using UnityEngine.InputSystem;

namespace GAT
{
	public class NavManagerDebug : MonoBehaviour
	{
		[SerializeField]
		private Color agentColor = new Color(0f, 1f, 0.5f, 0.8f);

		[SerializeField]
		private int dropdownHeight;

		private InputAction moveAction;

		private Vector3Int agentCell
		{
			get
			{
				return new Vector3Int(Mathf.FloorToInt(base.transform.position.x), Mathf.FloorToInt(base.transform.position.y), Mathf.FloorToInt(base.transform.position.z));
			}
			set
			{
				base.transform.position = new Vector3((float)value.x + 0.5f, value.y, (float)value.z + 0.5f);
			}
		}

		private void OnEnable()
		{
			moveAction = new InputAction("DebugMove", InputActionType.Value, null, null, null, "Vector2");
			moveAction.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
				.With("Left", "<Keyboard>/leftArrow")
				.With("Right", "<Keyboard>/rightArrow");
			moveAction.Enable();
		}

		private void OnDisable()
		{
			moveAction?.Disable();
			moveAction?.Dispose();
			moveAction = null;
		}

		private void Update()
		{
			if (!(World.navManager == null) && moveAction != null)
			{
				Vector2 vector = moveAction.ReadValue<Vector2>();
				if (!(vector == Vector2.zero) && moveAction.WasPerformedThisFrame())
				{
					Camera main = Camera.main;
					Vector3 vector2 = ((main != null) ? main.transform.forward : Vector3.forward);
					Vector3 vector3 = ((main != null) ? main.transform.right : Vector3.right);
					vector2.y = 0f;
					vector3.y = 0f;
					vector2.Normalize();
					vector3.Normalize();
					Vector3 vector4 = vector2 * vector.y + vector3 * vector.x;
					Side side = ((!(Mathf.Abs(vector4.x) > Mathf.Abs(vector4.z))) ? ((!(vector4.z > 0f)) ? Side.BACK : Side.FRONT) : ((vector4.x > 0f) ? Side.RIGHT : Side.LEFT));
					TryMove(side);
				}
			}
		}

		private void TryMove(Side side)
		{
			if (World.navManager.IsTransitionAllowedAndBothWalkable(agentCell, side))
			{
				Vector3Int vector3Int = Cell.allSides[(int)side];
				agentCell += vector3Int;
				SnapToTerrainHeight();
				return;
			}
			Vector3Int vector3Int2 = agentCell + Vector3Int.up;
			if (!World.navManager.IsTransitionAllowedAndBothWalkable(agentCell, Side.DOWN) && World.navManager.IsTransitionAllowedAndBothWalkable(vector3Int2, side))
			{
				Vector3Int vector3Int3 = Cell.allSides[(int)side];
				agentCell = vector3Int2 + vector3Int3;
				SnapToTerrainHeight();
			}
		}

		private void SnapToTerrainHeight()
		{
			Vector3Int cell = agentCell;
			if (World.heightfield != null)
			{
				int y = Mathf.FloorToInt(World.heightfield.GetWorldHeightAtQuadCenter(cell.x, cell.z));
				cell.y = y;
			}
			while (cell.y > 0 && !World.navManager.IsWalkableSurface(cell))
			{
				cell.y--;
			}
			agentCell = cell;
		}
	}
}
