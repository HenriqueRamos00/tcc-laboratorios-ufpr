-- Indice que sustenta o expurgo periodico do contador de tentativa de login.
--
-- Toda operacao de login entra pela chave primaria, e o expurgo e a unica consulta da tabela
-- que recorta por LAST_FAILURE_AT. Sem este indice ele varre a tabela inteira a cada
-- execucao, e a execucao cara seria justamente a da tabela que ja cresceu, que e o caso em
-- que o expurgo mais precisa rodar.
CREATE INDEX IX_LOGIN_ATTEMPT_LAST_FAILURE ON LOGIN_ATTEMPT (LAST_FAILURE_AT);
