================================================================================

Haiku 3.0+ Direct TCP Controller (4-Series)

================================================================================

Direct local TCP/IP control and real-time two-way feedback for Big Ass Fans

Haiku residential fans running firmware 3.0+ (Protobuf over SLIP, Port 31415).

Uses a standalone, zero-dependency SIMPL# library (HaikuSimplSharp.clz).



\--------------------------------------------------------------------------------

REQUIREMENTS \& SETUP

\--------------------------------------------------------------------------------

\- Crestron 4-Series control processor.

\- Fan must be provisioned onto the local 2.4 GHz Wi-Fi network via Bluetooth

&#x20; (BLE) using the Big Ass Fans mobile app.

\- Assign a static DHCP reservation to the fan and enter that IP in the

&#x20; IP Address parameter.

\- Ensure TCP Port 31415 is reachable between the processor and the fan VLAN.



\--------------------------------------------------------------------------------

INPUTS

\--------------------------------------------------------------------------------

\[Digital]

&#x20; Connect               : Pulse to open the TCP connection to the fan.

&#x20;                         Automatically reconnects every 5 seconds if dropped.

&#x20; Disconnect            : Pulse to close the TCP connection and stop retries.

&#x20; Poll\_Status           : Pulse to request a full state refresh from the fan.

&#x20;                         (Note: The fan pushes unsolicited updates automatically

&#x20;                         when controlled via handheld remote or mobile app.)

&#x20; Fan\_On / Fan\_Off      : Pulse to turn the fan motor on or off.

&#x20; Fan\_Auto              : Pulse to place the fan into SenseME Auto mode.

&#x20; Fan\_Whoosh\_On / Off   : Pulse to enable or disable Whoosh (natural breeze).

&#x20; Fan\_Reverse\_On / Off  : Pulse to set rotation to Reverse (winter) or Forward.

&#x20; Light\_On / Light\_Off  : Pulse to turn the light kit on or off.

&#x20; Light\_Auto            : Pulse to place the light kit into Auto mode.



\[Analog]

&#x20; Set\_Fan\_Speed         : Direct fan speed (0d = Off, 1d to 7d = Speed 1-7).

&#x20; Set\_Light\_Level       : Direct light brightness percentage (0d to 100d).



\--------------------------------------------------------------------------------

OUTPUTS

\--------------------------------------------------------------------------------

\[Digital]

&#x20; Connected\_Fb          : High while TCP socket is connected to port 31415.

&#x20; Fan\_Is\_On\_Fb          : High when fan mode is On or Auto.

&#x20; Fan\_Is\_Off\_FB         : High when fan mode is Off.

&#x20; Fan\_Auto\_Fb           : High when fan is in Auto mode.

&#x20; Fan\_Whoosh\_Fb         : High when Whoosh mode is active.

&#x20; Fan\_Direction\_Rev\_Fb  : High when fan rotation is set to Reverse.

&#x20; Fan\_Direction\_Fwd\_FB  : High when fan rotation is set to Forward.

&#x20; Light\_Is\_On\_Fb        : High when light mode is On or Auto.

&#x20; Light\_Is\_Off\_Fb       : High when light mode is Off.

&#x20; Light\_Auto\_Fb         : High when light is in Auto mode.

&#x20; Occupied\_Fb           : High when fan or light motion sensor detects occupancy.

&#x20; Has\_Light\_Fb          : High if the fan reports a downlight or uplight module.

&#x20;                         (Can be tied to a touchpanel visibility join.)



\[Analog]

&#x20; Fan\_Speed\_Fb          : Current fan speed (0d to 7d).

&#x20; Light\_Level\_Fb        : Current light brightness percentage (0d to 100d).



\[Serial]

&#x20; Fan\_Name\_Fb           : Room/device name configured in the Big Ass Fans app.



\--------------------------------------------------------------------------------

PARAMETERS

\--------------------------------------------------------------------------------

&#x20; IP Address            : IPv4 address of the Haiku fan (e.g., 192.168.1.50).

