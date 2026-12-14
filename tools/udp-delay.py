"""UDP relay for tools/check-lag-real.sh: listen on 127.0.0.1:<listen>, forward to 127.0.0.1:<target>, and hold each
packet for half the round trip in each direction. One client. Usage: udp-delay.py <listen> <target> <rtt_ms>"""
import asyncio
import sys

LISTEN, TARGET, ONEWAY = int(sys.argv[1]), int(sys.argv[2]), float(sys.argv[3]) / 2000


class Relay(asyncio.DatagramProtocol):
    def __init__(self):
        self.client = None

    def connection_made(self, transport):
        self.t = transport

    def datagram_received(self, data, addr):
        if addr == ("127.0.0.1", TARGET):
            dest = self.client
        else:
            self.client, dest = addr, ("127.0.0.1", TARGET)
        if dest:
            asyncio.get_running_loop().call_later(ONEWAY, self.t.sendto, data, dest)


async def main():
    await asyncio.get_running_loop().create_datagram_endpoint(Relay, local_addr=("127.0.0.1", LISTEN))
    await asyncio.Event().wait()

asyncio.run(main())
