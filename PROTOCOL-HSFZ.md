# HSFZ research

TCP diagnostics use port 6801. UDP discovery uses port 6811. The frame consists of a big-endian 32-bit body length, a big-endian 16-bit control word, and the body. The length excludes the six-byte header. A diagnostic body starts with a one-byte source and target followed by UDS. Control 0x0002 carries a transport acknowledgement. Tester 0xF4 and ZGW 0x10 are corroborated starting points. [Scapy](https://scapy.readthedocs.io/en/latest/api/scapy.contrib.automotive.bmw.hsfz.html) and [klartext](https://github.com/HadiCherkaoui/klartext).

Discovery sends an empty 0x0011 datagram. The documented identification string contains DIAGADR, BMWMAC and BMWVIN markers. Live discovery binds to a selected interface and uses its subnet broadcast. Loopback uses unicast. ECU VIN is read separately through UDS. [klartext](https://github.com/HadiCherkaoui/klartext) and [EdiabasLib port configuration](https://github.com/uholeschak/ediabaslib/blob/master/docs/EdiabasLib.config_file.md).

EdiabasLib responds to TCP 0x0012 with 0x0013 and body 00 F4. Scapy names 0x0013 status inquiry. The live F30 interpretation of terminal, status and voltage fields remains unverified. [EdiabasLib ENET transport](https://github.com/uholeschak/ediabaslib/blob/master/EdiabasLib/EdiabasLib/EdInterfaceEnet.cs).

TCP frames are read with exact header/body lengths, capped at 64 KiB, and correlated by ECU address, tester address and UDS service. Acknowledgements must match the address/payload prefix. A cancellation or timeout after dispatch retires the connection. A fresh read may reopen the route after rechecking the VIN. Protocol logging records direction, control word and size, and can be extended with loopback-only raw captures.
