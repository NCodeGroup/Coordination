-- The startup probe: proves the server runs Lua and lets this user run scripts, and returns the server section of INFO.
-- A service such as ElastiCache Serverless refuses INFO inside a script, so the script then returns the same two
-- fields from the constants that Lua scripts of Valkey read of their own server.
local info = redis.pcall('INFO', 'server')
if type(info) == 'string' then
  return info
end
local own = server or redis
return '# Server\r\nserver_name:' .. tostring(own.SERVER_NAME or '') .. '\r\nvalkey_version:' .. tostring(own.VALKEY_VERSION or '') .. '\r\n'
