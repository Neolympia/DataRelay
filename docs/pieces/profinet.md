# The PROFINET probe

What only the PROFINET probe knows: how the
[search of devices](../command-line.md#searching-for-devices) finds a device
over PROFINET, in two ways. Its last part is the bridge to the
[Siemens controller](siemens.md): how a CPU is told apart.

## At an address

At every address of the search it looks up PROFINET CM's endpoint mapper, on
UDP port 34964: the device says its kind, order number and firmware to
anyone who asks. The lookup opens no PROFINET connection, changes nothing in
the device, and needs no permission nor other software. It finds a device
whose SNMP is off, and goes through routers; a firewall on the way has to let
UDP 34964 out and the answers back, from whichever port they come.

## On the cable

On each of this computer's networks it sends one DCP "Identify All" and
listens for a little over two seconds. The devices on that cable answer with
their MAC, PROFINET name and address, those with no address, or one of
another network, included. DCP stops at the first router. DataRelay only
identifies: it never sets a name or an address.

DCP is carried in Ethernet frames, not in IP, so it needs what a program does
not have by default:

| System | What it needs |
| --- | --- |
| Windows | Npcap, installed by the plant: [windows-service.md](../windows-service.md#profinet-dcp-in-the-search-of-devices) |
| Linux service | `CAP_NET_RAW`, not given by the unit: [linux-service.md](../linux-service.md#profinet-dcp-in-the-search-of-devices) |
| Container | `CAP_NET_RAW` and the host's network: [container.md](../container.md#profinet-dcp-in-the-search-of-devices) |

Without it the search goes on by address, and the window marks the PROFINET
row as not active, with the reason:

| Reason | Meaning |
| --- | --- |
| Npcap missing | Npcap is not in `System32\Npcap` |
| Npcap refused | Npcap lists no network to DataRelay's account; it may be limited to administrators |
| Network permission missing | Linux refuses raw sockets: no `CAP_NET_RAW` |
| System not supported | Neither Windows nor Linux |

## With the Siemens controller

On the cable a CPU is a device of vendor 0x002A whose device id has 1 as its
high byte. At an address, where it says no ids, it is one whose order number
is a CPU's: `6ES7`, `6AG1` or `6AG2`, then 21, 31, 41 or 51 (S7-1200, S7-300,
S7-400, S7-1500 and ET 200SP). The PLC may say its order number and firmware
at its address alone: on the cable a CPU 1515F says neither.

Both ways were seen on the test bench, and a DCP answer was recorded from one
CPU 1515F (V2.8.3). Not seen: the lookup on UDP 34964 on a real CPU, a search
on a plant's cable under the service, and the ids and order numbers of other
CPUs, panels, communication modules and peripherals.
