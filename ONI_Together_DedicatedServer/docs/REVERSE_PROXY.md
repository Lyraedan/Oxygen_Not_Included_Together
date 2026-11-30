# Reverse proxy

Players reach the server directly over **UDP**. An HTTP reverse proxy cannot pass UDP on, so the server also listens on the **same port over TCP** and accepts a WebSocket there. The game's UDP packets travel inside it unchanged.

Players only enter the name, for example `oni.example.com`, without `https://`. The game asks by UDP first and tries the proxy (`https`, port 443) if there is no answer. A direct UDP connection is faster, so use the proxy only where UDP cannot be opened.

`WebSocketEnabled` / `ONI_WEBSOCKET_ENABLED=false` turns the TCP port off.

## The port

The proxy has to reach TCP 7777 of the server. In Docker both lines are needed, UDP alone gives `502 Bad Gateway`:

```yaml
ports:
  - "7777:7777/udp"
  - "7777:7777/tcp"
```

Test: `http://<server ip>:7777` in a browser shows a short text.

## Nginx Proxy Manager

Proxy host:

| Field | Value |
|---|---|
| Domain name | `oni.example.com` |
| Scheme | `http` |
| Forward hostname / IP | IP of the server, for example `192.168.0.10` |
| Forward port | `7777` |
| Websockets support | **on** |
| Cache assets | off |
| Block common exploits | on or off |
| SSL | a valid certificate, Force SSL and HTTP/2 may be on |
| Access list | publicly accessible |

Custom Nginx configuration (Advanced), optional, only if nginx closes quiet connections:

```
proxy_read_timeout 1h;
proxy_send_timeout 1h;
proxy_buffering off;
```

## nginx

```nginx
server {
    listen 443 ssl;
    http2 on;
    server_name oni.example.com;
    ssl_certificate /etc/ssl/oni/cert.pem;
    ssl_certificate_key /etc/ssl/oni/key.pem;

    location / {
        proxy_pass http://192.168.0.10:7777;
        proxy_http_version 1.1;
        proxy_set_header Upgrade $http_upgrade;
        proxy_set_header Connection "upgrade";
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $remote_addr;
        proxy_read_timeout 1h;
        proxy_send_timeout 1h;
        proxy_buffering off;
    }
}
```

## Good to know

- The certificate must be valid. Self-signed ones are refused.
- The domain must point to the proxy on port 443, and the server must be at `/`.
- Anyone can write `X-Forwarded-For`, so the server ignores it unless the proxy's IP is in `TrustedProxies` / `ONI_TRUSTED_PROXIES`. Without it, everyone behind the proxy shares one address: five wrong admin passwords lock the login for all of them, and at most 32 connections fit. With it, limits count per player. Only set it if players cannot reach TCP 7777 directly. The IP the server sees is in its log (`[WebTunnel] ... connected`); in Docker it can be the gateway, for example `172.17.0.1`, and then everyone who reaches the port looks the same, so leave it empty.
- A connection that sends nothing for 60 seconds is closed.
- The stretch from the player to the proxy is encrypted by TLS. Direct UDP is not.
- WebSocket runs over TCP: if a packet is lost, everything behind it waits. Expect more lag than with UDP on a bad connection.
- nginx can also forward real UDP with its `stream` module (`listen 7777 udp; proxy_pass 192.168.0.10:7777;`). In Nginx Proxy Manager that is a *Stream*. Then no WebSocket is needed, but the port has to be open.
