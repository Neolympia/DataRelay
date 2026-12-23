using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Stations;

namespace DataRelay.WebStudio.FourEyes;

// Whether a saved file needs a second person before it is applied, and how
// many people can be that person: with fewer than two, whoever of them saves
// a station has nobody to ask. A service account is none, since only a person
// approves.
public sealed record FourEyesView(bool On, int Approvers)
{
    public static FourEyesView Of(FourEyesSwitch fourEyes, UserStore users)
    {
        ArgumentNullException.ThrowIfNull(fourEyes);
        ArgumentNullException.ThrowIfNull(users);
        return new FourEyesView(fourEyes.On, users.All.Count(user => !user.IsService && user.Capabilities.Contains(Capability.ApproveStations)));
    }
}
