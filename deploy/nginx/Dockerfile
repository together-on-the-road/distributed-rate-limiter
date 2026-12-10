# The config is baked into the image rather than bind-mounted, so the balancer starts the same on every host
# (no SELinux relabelling on Fedora/RHEL, no host file permissions or line endings involved).
FROM nginx:1.27.5-alpine
COPY nginx.conf /etc/nginx/nginx.conf
