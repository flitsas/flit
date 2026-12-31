-- El archivo de origen trae «. además» en minúscula después de punto.
UPDATE comparendos SET descripcion_infraccion = replace(descripcion_infraccion, '. además', '. Además') WHERE descripcion_infraccion LIKE '%. además%';
