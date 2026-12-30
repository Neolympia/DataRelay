# check=skip=SecretsUsedInArgOrEnv
# (The check takes CREDENTIALS_DIRECTORY for a secret: it is only where one is;
# a parser directive has to be the file's first line.)

# DataRelay in a Linux container. The image holds the program only: the key
# that protects the data key arrives as a secret, everything else lives in the
# data volume.

# The page is built by Vite during the publish; Node comes from its own image
# rather than the distribution's, at the version CI uses, and npm at the one
# the page's package.json names.
FROM node:26-trixie-slim AS node
COPY src/DataRelay.WebStudio/web/package.json /page/
RUN npm install -g "$(node -p 'require("/page/package.json").packageManager')"

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
COPY --from=node /usr/local/bin/node /usr/local/bin/node
COPY --from=node /usr/local/lib/node_modules /usr/local/lib/node_modules
RUN ln -s ../lib/node_modules/npm/bin/npm-cli.js /usr/local/bin/npm
WORKDIR /source
COPY . .
RUN dotnet publish src/DataRelay.WebStudio -c Release -o /out/app
# The data folder as the volume starts out: the program's account alone may
# open it, as StateDirectoryMode=0700 does under systemd.
RUN install -d -m 700 /out/var/lib/datarelay

# Chiseled: no shell and no package manager for whoever takes the program
# over, and a non-root account (app, 1654) by default. "extra" carries ICU,
# which the page's six languages and SqlClient need.
FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled-extra

# What the image is, for whoever finds it in a registry: the source ties it to
# its repository there. All three are said here, since the base image may carry
# its own.
LABEL org.opencontainers.image.source="https://github.com/Neolympia/DataRelay" \
      org.opencontainers.image.version="0.2.0" \
      org.opencontainers.image.licenses="Apache-2.0"

COPY --from=build /out/app /app
COPY --from=build --chown=1654:1654 /out/var/lib/ /var/lib/
# The base image keeps each package's copyright file but not the licences those
# files name by their path, whose texts have to go with every copy.
COPY --from=build /usr/share/common-licenses/ /usr/share/common-licenses/
WORKDIR /app
USER 1654

# A container's log holds a plant's events, not a few lines for every request
# to the page. The base image's port for plain HTTP, which DataRelay never
# opens, is unset so that Kestrel does not warn at each start that it ignores
# it.
ENV DATARELAY_DATA=/var/lib/datarelay \
    Logging__LogLevel__Microsoft=Warning \
    ASPNETCORE_HTTP_PORTS=
# Inside the container the studio's own loopback port reaches nobody: the
# network port, HTTPS only, is the way in.
ENV DATARELAY_LISTEN=5443
# Where Docker and Kubernetes mount secrets: the key that protects the data
# key is the file datarelay-key-protector there, as systemd hands it over.
ENV CREDENTIALS_DIRECTORY=/run/secrets

VOLUME /var/lib/datarelay
EXPOSE 5443
ENTRYPOINT ["/app/DataRelay"]
