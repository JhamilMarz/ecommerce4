-- One database per service, owned by a login role with the same name.
-- PUBLIC can connect to every new database by default, so that privilege is revoked:
-- only the owner (and the superuser) can connect.

\getenv keycloak_password KEYCLOAK_DB_PASSWORD
\getenv platform_password PLATFORM_DB_PASSWORD
\getenv ops_password OPS_DB_PASSWORD
\getenv products_password PRODUCTS_DB_PASSWORD

CREATE ROLE keycloak LOGIN PASSWORD :'keycloak_password';
CREATE ROLE platform LOGIN PASSWORD :'platform_password';
CREATE ROLE ops LOGIN PASSWORD :'ops_password';
CREATE ROLE products LOGIN PASSWORD :'products_password';

CREATE DATABASE keycloak OWNER keycloak;
CREATE DATABASE platform OWNER platform;
CREATE DATABASE ops OWNER ops;
CREATE DATABASE products OWNER products;

REVOKE ALL ON DATABASE keycloak, platform, ops, products, postgres, template1 FROM PUBLIC;
