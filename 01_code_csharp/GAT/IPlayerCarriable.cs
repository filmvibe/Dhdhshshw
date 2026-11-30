namespace GAT
{
	public interface IPlayerCarriable
	{
		void OnPlayerGrabbed();

		void OnPlayerDropped();

		void OnHolstered(bool rightSide);

		void OnUnholstered();

		void OnHandSecondary();
	}
}
