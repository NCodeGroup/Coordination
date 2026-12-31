-- The startup probe: proves the server runs Lua and lets this user run scripts, and returns the server section of INFO.
-- A service such as ElastiCache Serverless refuses INFO inside a script, so the script then returns the same two
-- fields from the constants that Lua scripts of Valkey read of their own server, and leaves out a field whose
-- constant is missing, so the provider names it as unknown.
local info = redis.pcall('INFO', 'server')
if type(info) == 'string' then
  return info
end
local own = server or redis
local text = '# Server\r\n'
if own.SERVER_NAME then
  text = text .. 'server_name:' .. tostring(own.SERVER_NAME) .. '\r\n'
end
if own.VALKEY_VERSION then
  text = text .. 'valkey_version:' .. tostring(own.VALKEY_VERSION) .. '\r\n'
end
return text
