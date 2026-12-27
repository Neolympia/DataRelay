namespace DataRelay.WebStudio.Snapshot;

// What a restore does to the slots of the data key kept under the
// administrators' passwords. On says whether it is kept so; LeaveOnlyTo takes
// away the slots of everybody but the accounts named, unless none of them has
// one, and gives back what puts the slots as they were.
public sealed record RestoredSlots(bool On, Func<IReadOnlyCollection<string>, Action> LeaveOnlyTo);
