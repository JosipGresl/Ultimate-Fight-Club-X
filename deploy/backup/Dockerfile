FROM postgres:16
RUN apt-get update && apt-get install -y --no-install-recommends openssl
COPY backup.sh restore.sh loop.sh /usr/local/bin/
RUN chmod +x /usr/local/bin/backup.sh /usr/local/bin/restore.sh /usr/local/bin/loop.sh
ENTRYPOINT []
CMD ["loop.sh"]
