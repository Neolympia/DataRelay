namespace DataRelay.Engine.Search;

public enum SearchSourceKind
{
    // One of this computer's networks, by address.
    Network,

    // Addresses a person asked for.
    Range,

    // The devices others listed as their neighbours.
    Neighbours,

    // The cables of this computer's networks, by a probe that listens on
    // them.
    Link,
}
