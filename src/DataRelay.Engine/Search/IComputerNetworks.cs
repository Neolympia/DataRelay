namespace DataRelay.Engine.Search;

// The networks of the computer the search runs on, as they are now.
internal interface IComputerNetworks
{
    IReadOnlyList<SearchNetwork> All();
}
