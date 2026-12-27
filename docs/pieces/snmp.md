# The SNMP probe

What only the SNMP probe knows: how the [search of devices](../command-line.md#searching-for-devices)
finds a device by asking its address over SNMP. Its last part is the bridge
to the [Siemens controller](siemens.md): how a CPU is told apart.

## What it asks

At every address of the search it sends SNMP v1 reads (Get and GetNext) to
UDP port 161, and nothing else: it never writes. It needs no permission and
no other software, on Windows and on Linux, and goes through routers. A
firewall on the way has to let UDP 161 out and its answers back.

From a device that answers it reads:

- the system's description and name (MIB-II), from which its bridge tells
  the model, the order number and the firmware;
- the MAC of each interface;
- its LLDP ports, and the address each of its interfaces has;
- its LLDP neighbours, the devices on the other end of its cables. Those a
  bridge recognises are found too, with the port they were seen on, even
  when they have no address or one of another network. A managed switch lists
  its neighbours too, though it is not found itself.

A silent address costs a second. A device's walk stops after about three
seconds, and reads at most 256 rows of a table.

## The community

The community is the password of reading of SNMP v1, sent in clear: `public`
unless another is typed in the window's **SNMP community** field, or with
`--ask snmp.community` from a terminal. One community serves the whole
search, and every address searched receives it, whatever answers there: type
one only for networks and ranges whose computers may know it. DataRelay does
not keep it, and it goes neither into the logs nor into the audit log.

A device whose SNMP is off, or that has another community, does not answer;
the [PROFINET probe](profinet.md) may still find it.

## With the Siemens controller

A CPU is told from its description, as an S7-1500 writes it:

```text
Siemens, SIMATIC S7, CPU 1515F-2 PN, 6ES7 515-2FM01-0AB0, HW: Version 3, FW: Version V2.8.3, S C-...
```

Peripherals, panels and communication modules are left out. The name is the
PROFINET name of the interface asked, taken from its LLDP ports.

This was read from one CPU 1515F (V2.8.3). Other CPUs, the neighbours and
whether SNMP is on from the factory have not been seen.
